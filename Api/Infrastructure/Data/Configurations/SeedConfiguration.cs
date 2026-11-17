using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nemedi.CRM.Domain.Entities;

namespace Nemedi.CRM.Infrastructure.Data.Configurations;

public class TenantSeedConfiguration : IEntityTypeConfiguration<Tenant> {
    public void Configure(EntityTypeBuilder<Tenant> builder) {
        builder.HasData(new Tenant {
            Id = Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
            Code = "NEMEDI",
            BusinessName = "NEMEDI NETWORKS S.A.S.",
            CommercialName = "NEMEDI NETWORKS",
            PersonType = PersonType.Juridica,
            IdentificationType = IdentificationType.NIT,
            IdentificationNumber = "999000001",
            VerificationDigit = "8",
            LegalRepresentativeName = "Administrador Demo",
            LegalRepresentativeId = "1000000001",
            LegalRepresentativeEmail = "admin@example.com",
            LegalRepresentativePhone = "+57 601 000 0000",
            TaxRegime = "Común",
            IsTaxPayer = true,
            TaxAddress = "Dirección Demo 1",
            TaxCity = "Bogotá",
            TaxDepartment = "Cundinamarca",
            ContactName = "Administrador Demo",
            ContactEmail = "admin@example.com",
            ContactPhone = "+57 601 000 0000",
            ContactMobile = "+57 601 000 0000",
            Website = "https://www.example.com",
            Address = "Dirección Demo 1",
            AddressComplement = "Oficina Demo",
            City = "Bogotá",
            Department = "Cundinamarca",
            Country = "Colombia",
            PostalCode = "000000",
            BankName = "Banco Demo",
            BankAccountNumber = "000-000000-1",
            BankAccountType = "Corriente",
            PaymentTerms = "30 días",
            TimeZone = "America/Bogota",
            Language = "es",
            Currency = "COP",
            MaxUsers = 50,
            IsActive = true,
            Status = TenantStatus.Active,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "System"
        },
        new Tenant {
            Id = Guid.Parse("550e8400-e29b-41d4-a716-446655440005"),
            Code = "DEMO",
            BusinessName = "COMERCIAL DEMO S.A.S.",
            CommercialName = "COMERCIAL DEMO",
            PersonType = PersonType.Juridica,
            IdentificationType = IdentificationType.NIT,
            IdentificationNumber = "999000002",
            VerificationDigit = "7",
            LegalRepresentativeName = "Usuario Demo",
            LegalRepresentativeId = "1000000002",
            LegalRepresentativeEmail = "admin@demo.example.com",
            LegalRepresentativePhone = "+57 601 000 0001",
            TaxRegime = "Común",
            IsTaxPayer = true,
            TaxAddress = "Dirección Demo 2",
            TaxCity = "Medellín",
            TaxDepartment = "Antioquia",
            ContactName = "Usuario Demo",
            ContactEmail = "admin@demo.example.com",
            ContactPhone = "+57 601 000 0001",
            ContactMobile = "+57 601 000 0001",
            Website = "https://www.example.com",
            Address = "Dirección Demo 2",
            AddressComplement = "Oficina Demo",
            City = "Medellín",
            Department = "Antioquia",
            Country = "Colombia",
            PostalCode = "000000",
            BankName = "Banco Demo",
            BankAccountNumber = "000-000000-2",
            BankAccountType = "Corriente",
            PaymentTerms = "15 días",
            TimeZone = "America/Bogota",
            Language = "es",
            Currency = "COP",
            MaxUsers = 25,
            IsActive = true,
            Status = TenantStatus.Active,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "System"
        });
    }
}

public class UserSeedConfiguration : IEntityTypeConfiguration<User> {
    public void Configure(EntityTypeBuilder<User> builder) {
        var tenantId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000");
        var demoTenantId = Guid.Parse("550e8400-e29b-41d4-a716-446655440005");

        builder.HasData(new User {
            Id = "550e8400-e29b-41d4-a716-446655440001",
            TenantId = tenantId.ToString(),
            FirstName = "Admin",
            LastName = "Demo",
            UserName = "admin@example.com",
            Email = "admin@example.com",
            EmailConfirmed = true,
            PhoneNumber = "+57 601 000 0000",
            PhoneNumberConfirmed = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        },
        new User {
            Id = "550e8400-e29b-41d4-a716-446655440006",
            TenantId = demoTenantId.ToString(),
            FirstName = "Usuario",
            LastName = "Demo",
            UserName = "admin@demo.example.com",
            Email = "admin@demo.example.com",
            EmailConfirmed = true,
            PhoneNumber = "+57 601 000 0001",
            PhoneNumberConfirmed = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
    }
}

public class RoleSeedConfiguration : IEntityTypeConfiguration<Role> {
    public void Configure(EntityTypeBuilder<Role> builder) {
        var tenantId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000");
        var demoTenantId = Guid.Parse("550e8400-e29b-41d4-a716-446655440005");

        builder.HasData(
            new Role {
                Id = "550e8400-e29b-41d4-a716-446655440002",
                TenantId = tenantId.ToString(),
                Name = "SuperAdmin",
                NormalizedName = "SUPERADMIN",
                Description = "Super Administrator con acceso completo al sistema"
            },
            new Role {
                Id = "550e8400-e29b-41d4-a716-446655440003",
                TenantId = tenantId.ToString(),
                Name = "Admin",
                NormalizedName = "ADMIN",
                Description = "Administrator con acceso administrativo"
            },
            new Role {
                Id = "550e8400-e29b-41d4-a716-446655440004",
                TenantId = tenantId.ToString(),
                Name = "User",
                NormalizedName = "USER",
                Description = "Usuario estándar del sistema"
            },
            // Roles para COMERCIAL DEMO S.A.S.
            new Role {
                Id = "550e8400-e29b-41d4-a716-446655440007",
                TenantId = demoTenantId.ToString(),
                Name = "Admin",
                NormalizedName = "ADMIN",
                Description = "Administrator con acceso administrativo"
            },
            new Role {
                Id = "550e8400-e29b-41d4-a716-446655440008",
                TenantId = demoTenantId.ToString(),
                Name = "User",
                NormalizedName = "USER",
                Description = "Usuario estándar del sistema"
            }
        );
    }
}

public class SubscriptionSeedConfiguration : IEntityTypeConfiguration<Subscription> {
    public void Configure(EntityTypeBuilder<Subscription> builder) {
        var nemediTenantId = Guid.Parse("550e8400-e29b-41d4-a716-446655440000");
        var demoTenantId = Guid.Parse("550e8400-e29b-41d4-a716-446655440005");

        builder.HasData(
            // Suscripción para NEMEDI (proveedor del servicio) - Sin expiración
            new Subscription {
                Id = Guid.Parse("550e8400-e29b-41d4-a716-446655440009"),
                TenantId = nemediTenantId.ToString(),
                PlanName = "Enterprise Provider",
                Status = SubscriptionStatus.Active,
                StartDate = DateTime.UtcNow,
                EndDate = DateTime.UtcNow.AddYears(100), // Nunca expira
                Price = 0,
                Currency = "COP",
                MaxUsers = 100,
                IsTrial = false,
                CreatedAt = DateTime.UtcNow
            },
            // Suscripción para COMERCIAL DEMO S.A.S. - 1 año activa
            new Subscription {
                Id = Guid.Parse("550e8400-e29b-41d4-a716-446655440010"),
                TenantId = demoTenantId.ToString(),
                PlanName = "Professional",
                Status = SubscriptionStatus.Active,
                StartDate = DateTime.UtcNow,
                EndDate = DateTime.UtcNow.AddYears(1),
                Price = 100000, // Precio anual en COP
                Currency = "COP",
                MaxUsers = 25,
                IsTrial = true,
                CreatedAt = DateTime.UtcNow
            }
        );
    }
}