using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nemedi.CRM.Api.Migrations {
    /// <inheritdoc />
    public partial class PopulateClassifierCodes : Migration {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) {
            // Generate codes for classifiers that don't have them
            migrationBuilder.Sql(@"
                UPDATE Classifiers
                SET Code = 'UNIT_' + CAST(Id AS VARCHAR(10))
                WHERE Code IS NULL OR Code = ''
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) {
            // Optional: revert codes
            migrationBuilder.Sql(@"
                UPDATE Classifiers
                SET Code = NULL
                WHERE Code LIKE 'UNIT_%'
            ");
        }
    }
}
