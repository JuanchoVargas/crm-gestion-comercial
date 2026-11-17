# CRM de gestión comercial

CRM/ERP multi-tenant para distribuidoras: catálogo de productos por marca, listas de precios,
clientes, compras, inventario, ventas y caja. Una sola instalación atiende a varias empresas
(tenants) con los datos aislados entre sí.

El backend es una API REST en ASP.NET Core y el frontend una SPA en Vue 3. El sistema está en
operación con un cliente piloto; esta copia no incluye datos, configuración ni scripts de ese
despliegue.

## Stack

| Capa | Tecnología |
|---|---|
| API | .NET 8, ASP.NET Core 8, Entity Framework Core 8 (SQL Server) |
| Autenticación | ASP.NET Core Identity + JWT Bearer, roles `SuperAdmin`, `Admin` y `User` |
| Librerías de la API | DevExtreme.AspNet.Data (grids con filtrado y paginado en servidor), ClosedXML (importación y exportación Excel), MailKit (correo), Serilog, Swashbuckle |
| Frontend | Vue 3, Vite 6, Pinia, Vue Router 4, DevExtreme 23.1, Axios, ExcelJS |
| Pruebas | xUnit, EF Core InMemory y SQLite, `WebApplicationFactory` (Microsoft.AspNetCore.Mvc.Testing) |

## Módulos

- **Catálogo:** marcas con un asistente de parametrización (grupos, subgrupos y presentaciones
  permitidas), productos con SKU generado en el servidor, unidades de medida, clasificadores e
  importación de productos desde Excel con vista previa.
- **Precios:** listas de precios con márgenes por marca, precios propios por presentación,
  generación masiva, consulta de precio resuelto y costos de compra.
- **Clientes:** ruta de despacho derivada de la localidad, lista de precios por cliente y marca,
  búsqueda e importación desde Excel.
- **Compras:** proveedores y las marcas que surten, sugerido de compra a partir de faltantes y
  órdenes de compra con recepción contra factura.
- **Inventario:** bodegas, existencias con mínimos, entradas, salidas, ajustes, kardex,
  existencias a una fecha de corte, inventario valorizado, alertas de stock e importación de
  existencias.
- **Ventas:** cotizaciones, pedidos con despacho, venta directa de mostrador (pagos, anulación e
  impresión) y vendedores.
- **Caja:** cuentas de dinero por método de pago, movimientos, transferencias entre cuentas y
  cierre diario.
- **Panel:** indicadores comerciales, de rentabilidad y de valorización del inventario.
- **Usuarios:** registro, activación y recuperación de cuenta por correo, cambio obligatorio de
  contraseña y administración de tenants.

## Arquitectura

- **Tenant por claim del JWT.** Al iniciar sesión, la API emite un token con el claim
  `tenant_id`. `TenantService` lo lee en cada petición y el `ApplicationDbContext` lo usa en sus
  filtros globales.
- **Filtros globales de EF Core.** 43 filtros (`HasQueryFilter`) comparan `TenantId` con el tenant
  de la petición y, en las entidades con borrado lógico, excluyen `IsDeleted`. Si no hay tenant,
  las consultas no devuelven filas. Saltarse los filtros exige llamar `IgnoreQueryFilters()` de
  forma explícita (por ejemplo, en el inicio de sesión o para validar unicidad contra registros
  borrados).
- **Borrado lógico auditado.** Los controladores no borran registros físicamente: marcan
  `IsDeleted` y el `DbContext` anota automáticamente quién y cuándo (`DeletedAt`, `DeletedBy`)
  al guardar.
- **Autorización segura por defecto.** La política por defecto exige un usuario autenticado; los
  endpoints públicos (inicio de sesión, activación, recuperación) se marcan con
  `[AllowAnonymous]`. Las operaciones de administración piden los roles `Admin` o `SuperAdmin`.
- **Alcance por funcionalidad.** Un filtro de autorización (`PilotScopeFilter`) limita, con una
  lista fija en el código, qué controladores responden cuando `Pilot:Enabled` está activo. Ocultar
  un menú en el frontend no se considera seguridad.
- **Clave de firma obligatoria.** `JwtKeyGuard` es el único punto que lee `Jwt:Key`. Si falta, es
  un marcador o es más corta de lo que exige HS256, la API no arranca.
- **Errores sin detalles internos.** Fuera de Development, un error no controlado responde un 500
  genérico con un código de correlación; la excepción solo va al log.

```
Api/            API REST (Controllers, Domain, Infrastructure, Migrations)
Api.Tests/      Pruebas de la API (xUnit)
Front/          SPA en Vue 3 + Vite
```

## Cómo correrlo en local

Requisitos: SDK de .NET 8 o posterior, Node.js 18 o posterior y, para levantar la API, SQL Server.

### Pruebas (no necesitan base de datos)

```bash
dotnet build
dotnet test
```

Las pruebas usan EF Core InMemory o SQLite y una API en memoria (`WebApplicationFactory`), así
que no necesitan SQL Server ni configuración local.

### API

La API se corre en el entorno **Development**. El repositorio no trae `launchSettings.json`;
sin indicar el entorno, la API arranca como Production: no lee user-secrets, exige
`Cors:AllowedOrigins` y no publica Swagger.

1. Copia `Api/appsettings.example.json` como `Api/appsettings.Development.json` y ajusta la
   cadena de conexión (`ConnectionStrings:DefaultConnection`). Ese archivo no se versiona.
2. Define la clave de firma de los JWT. **La API no arranca sin ella**, ni con el marcador que
   trae el ejemplo. Usa user-secrets (el `UserSecretsId` ya está en `Api/Api.csproj`) o una
   variable de entorno, nunca un archivo versionado:

   En bash:

   ```bash
   dotnet user-secrets set "Jwt:Key" "$(openssl rand -base64 48)" --project Api
   ```

   En PowerShell:

   ```powershell
   $b = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
   dotnet user-secrets set "Jwt:Key" ([Convert]::ToBase64String($b)) --project Api
   ```

   O como variable de entorno: `Jwt__Key=<clave aleatoria de al menos 32 bytes>`.
3. Arranca la API desde la raíz del repositorio:

   ```bash
   dotnet run --project Api -- --environment Development
   ```

   Escucha en `http://localhost:5000`, montada bajo `/api`: Swagger queda en
   `http://localhost:5000/api/swagger` y `GET /api/v1/test/ping` responde sin base de datos.

   El ejemplo trae `Pilot:Enabled=true`, que deja responder solo a los controladores del alcance
   del piloto (los demás devuelven 403, `ping` incluido). Para explorar todos, pon
   `Pilot:Enabled` en `false` en tu `appsettings.Development.json` o usa la variable
   `Pilot__Enabled=false`.

**Base de datos.** El esquema actual se administra con scripts SQL que no se incluyen en esta
copia. Las migraciones de EF Core de `Api/Migrations` son de una etapa temprana del proyecto y no
crean el esquema completo (no traen, por ejemplo, ventas, cotizaciones ni caja). Para revisar el
código y correr las pruebas no hace falta base de datos.

### Frontend

```bash
cd Front
npm ci
npm run dev      # http://localhost:3000, usa la API en http://localhost:5000/
npm run build    # genera Front/dist
```

La URL de la API se configura en `Front/.env.development` (`VITE_API_BASE_URL`).

La interfaz usa un tema comercial de Bootstrap y Font Awesome Pro, que no se incluyen en el
repositorio por licencia: el frontend compila sin ellos, pero estilos e íconos no se ven como
en producción.

## En desarrollo

- **Empleados:** el controlador y la pantalla existen, pero devuelven datos de ejemplo fijos.
- **Usuarios por tenant y panel de tenants:** las pantallas usan datos de ejemplo; aún no están
  conectadas a la API.
- **Suscripciones:** el modelo existe, y también un job de evaluación y un middleware de
  cumplimiento, pero estos dos últimos no están conectados en `Program.cs`.
- **Inicio de sesión con cuenta corporativa (Microsoft):** el código de cliente es heredado y está
  desactivado en `Front/public/data/config.json`.
- **Esquema reproducible:** falta llevar el esquema actual a migraciones o a scripts incluidos en
  el repositorio.
- **Pruebas end-to-end:** existen suites de Playwright, pero dependen de datos del entorno del
  piloto y no se incluyen en esta copia.

---

Código publicado como muestra de trabajo; todos los derechos reservados.
