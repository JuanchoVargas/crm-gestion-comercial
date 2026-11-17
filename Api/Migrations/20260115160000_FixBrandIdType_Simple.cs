using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nemedi.CRM.Api.Migrations {
    /// <inheritdoc />
    public partial class FixBrandIdType_Simple : Migration {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) {
            // Ejecutar SQL directo para cambiar el tipo de dato de BrandId
            migrationBuilder.Sql(@"
                -- Si la columna BrandId existe con tipo VARCHAR, cambiarla a UNIQUEIDENTIFIER
                IF EXISTS (SELECT * FROM INFORMATION_SCHEMA.COLUMNS 
                          WHERE TABLE_NAME = 'Products' AND COLUMN_NAME = 'BrandId' 
                          AND DATA_TYPE = 'varchar')
                BEGIN
                    -- Primero eliminar la FK
                    IF OBJECT_ID('FK_Products_Brands_BrandId', 'F') IS NOT NULL
                        ALTER TABLE [Products] DROP CONSTRAINT [FK_Products_Brands_BrandId]
                    
                    -- Eliminar los índices
                    IF EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[Products]') AND name = N'IX_Products_TenantId_BrandId')
                        DROP INDEX [IX_Products_TenantId_BrandId] ON [Products]
                    
                    IF EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[Products]') AND name = N'IX_Products_BrandId')
                        DROP INDEX [IX_Products_BrandId] ON [Products]
                    
                    -- Crear columna temporal con tipo correcto
                    ALTER TABLE [Products] ADD [BrandId_temp] [uniqueidentifier] NULL
                    
                    -- Copiar datos convertidos
                    UPDATE [Products] SET [BrandId_temp] = TRY_CAST([BrandId] AS uniqueidentifier)
                    
                    -- Eliminar columna vieja
                    ALTER TABLE [Products] DROP COLUMN [BrandId]
                    
                    -- Renombrar temp a BrandId
                    EXEC sp_rename '[Products].[BrandId_temp]', 'BrandId', 'COLUMN'
                    
                    -- Recrear el índice
                    CREATE INDEX [IX_Products_TenantId_BrandId] ON [Products]([TenantId], [BrandId])
                    
                    -- Recrear la FK
                    ALTER TABLE [Products] 
                    ADD CONSTRAINT [FK_Products_Brands_BrandId] 
                    FOREIGN KEY ([BrandId]) REFERENCES [Brands]([Id]) ON DELETE SET NULL
                END
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) {
            // Para revertir, cambiar nuevamente a VARCHAR
            migrationBuilder.Sql(@"
                IF EXISTS (SELECT * FROM INFORMATION_SCHEMA.COLUMNS 
                          WHERE TABLE_NAME = 'Products' AND COLUMN_NAME = 'BrandId' 
                          AND DATA_TYPE = 'uniqueidentifier')
                BEGIN
                    ALTER TABLE [Products] DROP CONSTRAINT [FK_Products_Brands_BrandId]
                    DROP INDEX [IX_Products_TenantId_BrandId] ON [Products]
                    ALTER TABLE [Products] ADD [BrandId_temp] [varchar](100) NULL
                    UPDATE [Products] SET [BrandId_temp] = CAST([BrandId] AS varchar(100))
                    ALTER TABLE [Products] DROP COLUMN [BrandId]
                    EXEC sp_rename '[Products].[BrandId_temp]', 'BrandId', 'COLUMN'
                    CREATE INDEX [IX_Products_TenantId_BrandId] ON [Products]([TenantId], [BrandId])
                    ALTER TABLE [Products] 
                    ADD CONSTRAINT [FK_Products_Brands_BrandId] 
                    FOREIGN KEY ([BrandId]) REFERENCES [Brands]([Id]) ON DELETE SET NULL
                END
            ");
        }
    }
}
