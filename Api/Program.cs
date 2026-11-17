using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Nemedi.CRM.Api.Controllers;
using Nemedi.CRM.Api.Filters;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Api.Jobs;
using Nemedi.CRM.Api.Middleware;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using Quartz;
using System.Text;
using Nemedi.CRM.Api.Infrastructure.Email;
using Serilog;
using Serilog.Events;
using Serilog.Sinks.ApplicationInsights.TelemetryConverters;
using Nemedi.CRM.Api.Infrastructure.Middleware;
using Nemedi.CRM.Infrastructure.Data.Seed;
using Nemedi.CRM.Infrastructure.Data.Services;
using System.Text.Json.Serialization;

// Bootstrap Serilog early to catch startup errors
Log.Logger = new LoggerConfiguration()
	.MinimumLevel.Override("Microsoft", LogEventLevel.Information)
	.Enrich.FromLogContext()
	.WriteTo.Console()
	.CreateBootstrapLogger();

var builder = WebApplication.CreateBuilder(args);

// Replace default logging with Serilog
builder.Host.UseSerilog((hostingContext, loggerConfig) => {
	var aiConnStr = hostingContext.Configuration["ApplicationInsights:ConnectionString"];
	loggerConfig
		.ReadFrom.Configuration(hostingContext.Configuration)
		.MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
		.Enrich.FromLogContext()
		.WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {CorrelationId:l} {Message:lj}{NewLine}{Exception}");

	// File sink (optional; path from config or default logs/app.log)
	// Cada línea lleva el código de seguimiento (CorrelationId) de la petición: es el que
	// recibe el usuario en los errores del servidor, y con él soporte encuentra la traza.
	var logPath = hostingContext.Configuration["Serilog:WriteTo:File:Path"] ?? "logs/app.log";
	loggerConfig.WriteTo.File(logPath, rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7,
		outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {CorrelationId:l} {Message:lj}{NewLine}{Exception}");

	// Application Insights sink if configured
	if (!string.IsNullOrWhiteSpace(aiConnStr)) {
		loggerConfig.WriteTo.ApplicationInsights(
			connectionString: aiConnStr,
			telemetryConverter: new TraceTelemetryConverter());
	}
});

// Add services to the container.
builder.Services.AddControllers(options => {
		// F2: gating del piloto (allowlist de módulos) + bloqueo de contraseña temporal
		options.Filters.Add<PilotScopeFilter>();
		options.Filters.Add<MustChangePasswordFilter>();
	})
	.AddJsonOptions(options => {
		// Accept and emit enum values as strings (e.g., "Juridica")
		options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
		// 2026-09-18 (H6): todo DateTime sale como instante UTC con "Z"; el front
		// convierte a America/Bogota (ver Infrastructure/UtcDateTimeJsonConverter).
		options.JsonSerializerOptions.Converters.Add(new UtcDateTimeJsonConverter());
		options.JsonSerializerOptions.Converters.Add(new UtcNullableDateTimeJsonConverter());
		// oct 2026: un JSON mal formado responde el 400 automático con "The input was not valid."
		// en lugar del mensaje de la excepción de System.Text.Json (nombres de tipos .NET y
		// posición en el cuerpo). El front no muestra ese texto: dice que hay datos no válidos.
		options.AllowInputFormatterExceptionMessages = false;
	});
// Application Insights (enabled when connection string is configured)
var aiConnectionString = builder.Configuration["ApplicationInsights:ConnectionString"];
if (!string.IsNullOrWhiteSpace(aiConnectionString)) {
	builder.Services.AddApplicationInsightsTelemetry(options => {
		options.ConnectionString = aiConnectionString;
		options.EnableAdaptiveSampling = false; // keep all in lower traffic envs
	});
}
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c => {
	c.SwaggerDoc("v1", new OpenApiInfo { Title = "NemediCRM API v1", Version = "v1" });
	// Ensure the generated document has a valid version field
	c.DocumentFilter<Nemedi.CRM.Api.Infrastructure.Swagger.EnsureOpenApiVersionDocumentFilter>();
	// Include everything in the 'v1' swagger doc. Filtering by RelativePath caused some
	// operations to be omitted when route templates differ; keeping docName-based inclusion
	// is simpler and ensures all controllers are considered.
	c.DocInclusionPredicate((docName, apiDesc) => docName == "v1");

	// JWT Bearer security definition
	var securityScheme = new OpenApiSecurityScheme {
		Name = "Authorization",
		Description = "Enter 'Bearer <token>'",
		In = ParameterLocation.Header,
		Type = SecuritySchemeType.Http,
		Scheme = "bearer",
		BearerFormat = "JWT",
		Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
	};
	c.AddSecurityDefinition("Bearer", securityScheme);
	c.AddSecurityRequirement(new OpenApiSecurityRequirement {
		{ securityScheme, Array.Empty<string>() }
	});
});

// Database: Always use SQL Server
builder.Services.AddDbContext<ApplicationDbContext>(options => {
	options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection"));
});

// Identity
builder.Services
	.AddIdentityCore<User>(options => {
		options.User.RequireUniqueEmail = true;
	})
	.AddRoles<Role>()
	.AddEntityFrameworkStores<ApplicationDbContext>()
	.AddSignInManager()
	.AddDefaultTokenProviders();

// JWT Authentication - temporalmente simplificado
builder.Services.AddAuthentication(options => {
	options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
	options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options => {
	// Sin fallback: una clave JWT hardcodeada en el repo permitiría forjar tokens.
	// Este lambda corre perezoso (primer request); el chequeo que impide ARRANCAR
	// sin clave válida está justo después de builder.Build().
	var jwtKey = JwtKeyGuard.ObtenerClave(builder.Configuration);
	var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "NemediCRM";
	var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "NemediCRM";

	options.TokenValidationParameters = new TokenValidationParameters {
		ValidateIssuer = true,
		ValidateAudience = true,
		ValidateLifetime = true,
		ValidateIssuerSigningKey = true,
		ValidIssuer = jwtIssuer,
		ValidAudience = jwtAudience,
		IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
	};
});

// Authorization policies
builder.Services.AddAuthorization(options => {
	options.AddPolicy("AdminOnly", policy =>
		policy.RequireRole("Admin", "SuperAdmin"));
	options.AddPolicy("SuperAdminOnly", policy =>
		policy.RequireRole("SuperAdmin"));
	// 2026-09-17 (auditoría H9 / Bloque 2C): seguro por defecto. Todo endpoint sin
	// [Authorize] exige usuario autenticado; lo público lleva [AllowAnonymous]
	// explícito (login, validate-email, flujos de activar/recuperar, ping/health).
	// Antes seis controladores quedaban anónimos y solo los tapaba el
	// PilotScopeFilter, que es temporal. AuthPolicyTests lo verifica con el
	// piloto APAGADO.
	options.FallbackPolicy = new AuthorizationPolicyBuilder()
		.RequireAuthenticatedUser()
		.Build();
});

// CORS — orígenes desde configuración (Cors:AllowedOrigins); en desarrollo
// caen por defecto a los puertos locales habituales.
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
if (corsOrigins == null || corsOrigins.Length == 0) {
	if (!builder.Environment.IsDevelopment())
		throw new InvalidOperationException("Cors:AllowedOrigins no está configurada. En producción debe restringirse al dominio real (p.ej. https://crm.example.com).");
	corsOrigins = new[] { "http://localhost:3000", "http://localhost:5173", "http://localhost:8080", "https://localhost:3000", "https://localhost:5173", "https://localhost:8080" };
}
builder.Services.AddCors(options => {
	options.AddPolicy("AllowSpecificOrigins", policy => {
		policy.WithOrigins(corsOrigins)
					 .AllowAnyMethod()
					 .AllowAnyHeader()
					 // Sin esto el navegador OCULTA Content-Disposition en llamadas
					 // cross-origin (dev: front :3000 → API :5000) y las descargas
					 // por blob se guardan sin nombre ni extensión.
					 .WithExposedHeaders("Content-Disposition", "x-correlation-id")
					 .AllowCredentials();
	});
});

// Services básicos
builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<ITenantService, TenantService>();
builder.Services.AddScoped<ITenantManagementService, TenantManagementService>();
builder.Services.AddScoped<ISubscriptionService, SubscriptionService>();
builder.Services.AddScoped<IPriceCalculationService, PriceCalculationService>();
builder.Services.AddScoped<IClassifierService, ClassifierService>();
builder.Services.AddScoped<IInventoryMovementService, Nemedi.CRM.Infrastructure.Data.Services.InventoryMovementService>();
builder.Services.AddScoped<ISkuGeneratorService, Nemedi.CRM.Infrastructure.Data.Services.SkuGeneratorService>();
builder.Services.AddScoped<ICostResolutionService, Nemedi.CRM.Infrastructure.Data.Services.CostResolutionService>();
builder.Services.AddScoped<IPriceResolutionService, Nemedi.CRM.Infrastructure.Data.Services.PriceResolutionService>();
builder.Services.AddScoped<IInventoryValuationService, Nemedi.CRM.Infrastructure.Data.Services.InventoryValuationService>();

// Email settings and service
var emailSettings = new EmailSettings();
builder.Configuration.GetSection("Email").Bind(emailSettings);

// Compute physical root directory: one level above where the API runs (content root)
// Example layout (hosting):
//  - <physicalRoot>\
//    - api\    <-- API content root (builder.Environment.ContentRootPath)
//    - store\  <-- store directory used by frontend and email templates
var contentRootPath = builder.Environment.ContentRootPath ?? string.Empty;
var physicalRoot = contentRootPath;
try {
	var parent = System.IO.Path.GetDirectoryName(contentRootPath.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
	if (!string.IsNullOrEmpty(parent)) physicalRoot = parent;
} catch {
	physicalRoot = contentRootPath;
}

// Register AppPaths singleton so other services/controllers can reuse it
var appPaths = new Nemedi.CRM.Api.Infrastructure.AppPaths { PhysicalRootDir = physicalRoot };
builder.Services.AddSingleton(appPaths);

// Resolve LocalStoreDir as PhysicalRootDir\store (do not rely on configuration)
emailSettings.LocalStoreDir = System.IO.Path.Combine(physicalRoot, "store");

// FrontBaseUrl: prefer configuring at root but store in AppPaths so it's available everywhere
var frontBaseUrl = builder.Configuration["FrontBaseUrl"] ?? appPaths.FrontBaseUrl;
if (!string.IsNullOrWhiteSpace(frontBaseUrl)) {
	if (!frontBaseUrl.EndsWith("/")) frontBaseUrl += "/";
	// Store in AppPaths (global canonical source)
	appPaths.FrontBaseUrl = frontBaseUrl;
}
builder.Services.AddSingleton(emailSettings);
builder.Services.AddSingleton<IEmailService, SmtpEmailService>();
builder.Services.AddScoped<ClassifierSeeder>();
builder.Services.AddScoped<Nemedi.CRM.Infrastructure.Data.Seeders.SupplierSeeder>();

var app = builder.Build();

// Sin Jwt:Key válida la API no arranca (falta, vacía, marcador sin reemplazar o corta).
// Va aquí y no solo en AddJwtBearer porque ese lambda corre recién en el primer request:
// la app subía "sana" y fallaba después. Ver JwtKeySinRespaldoTests.
JwtKeyGuard.ObtenerClave(app.Configuration);

// In development, mount the app under "/api" to match the frontend dev server
// which commonly requests endpoints under /api/v1/.... In production the
// reverse-proxy or IIS may already route /api to the application, so we only
// set the PathBase for Development to avoid changing production behavior.
if (app.Environment.IsDevelopment()) {
	app.UsePathBase("/api");
}
// Ensure a correlation id is present and pushed to LogContext before request logging
app.UseCorrelationId();

// Fuera de Development, un error no controlado responde un 500 genérico con el código de
// seguimiento; la excepción (con su traza) va solo al log, con el mismo CorrelationId
// (oct 2026). En Development sigue la página de errores de desarrollo que agrega .NET.
if (!app.Environment.IsDevelopment()) {
	app.UseExceptionHandler(errorApp => errorApp.Run(async context => {
		var correlationId = Nemedi.CRM.Api.Infrastructure.Middleware.CorrelationIdMiddleware.Get(context);
		var error = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
		if (error != null) ServerErrors.Log(context, error, correlationId);
		context.Response.StatusCode = StatusCodes.Status500InternalServerError;
		context.Response.ContentType = "application/json; charset=utf-8";
		await context.Response.WriteAsJsonAsync(new {
			error = ServerErrors.Message(null, correlationId),
			correlationId,
		});
	}));
}

// Add Serilog HTTP request logging with correlation id
app.UseSerilogRequestLogging(options => {
	options.GetLevel = (httpContext, elapsed, ex) =>
		ex != null || httpContext.Response.StatusCode >= 500 ? LogEventLevel.Error : LogEventLevel.Information;
});

// Swagger SOLO en Development — en producción no se expone la superficie de la API.
if (app.Environment.IsDevelopment()) {
	app.UseSwagger();
	app.UseSwaggerUI(c => {
		// Use a relative Swagger endpoint so the UI works when the app is hosted under a path
		// (for example: https://host/<path>/api/swagger/index.html). A leading slash points
		// to the domain root (/swagger/...), which can cause the UI to fetch the wrong URL
		// behind reverse proxies or when the app is mounted under a path. Using a relative
		// path ensures the spec is requested from the same base path as the UI.
		c.SwaggerEndpoint("v1/swagger.json", "NemediCRM API v1");
		c.DocumentTitle = "NemediCRM API Docs";
	});
} else {
	// HTTPS forzado en producción (IIS ya sirve TLS; esto cubre accesos directos)
	app.UseHsts();
	app.UseHttpsRedirection();
}

// CORS debe ir ANTES de autenticación y autorización
app.UseCors("AllowSpecificOrigins");

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// Health / info endpoint: root path returns API name and version
app.MapGet("/", () => Results.Json(new {
	name = "NemediCRM API",
	version = "v1",
	contentRoot = app.Environment.ContentRootPath,
	physicalRoot
}));

// NOTE: Automatic EF Core migrations and programmatic seeding have been removed.
// Database schema and seed data must be applied via SQL scripts (not included in this copy) prior to starting the application.
// This project no longer runs `Database.Migrate()` at startup. See the README.

app.Run();
// Necesario para WebApplicationFactory<Program> (tests de integración piloto-coverage)
public partial class Program { }
