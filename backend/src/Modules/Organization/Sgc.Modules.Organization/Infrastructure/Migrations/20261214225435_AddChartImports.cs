using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sgc.Shared.Infrastructure.Persistence;

#nullable disable

namespace Sgc.Modules.Organization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddChartImports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "chart_imports",
                schema: "organization",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    imported_by = table.Column<Guid>(type: "uuid", nullable: false),
                    imported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    units_sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: true),
                    units_created = table.Column<int>(type: "integer", nullable: true),
                    units_updated = table.Column<int>(type: "integer", nullable: true),
                    units_unchanged = table.Column<int>(type: "integer", nullable: true),
                    positions_sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: true),
                    positions_created = table.Column<int>(type: "integer", nullable: true),
                    positions_updated = table.Column<int>(type: "integer", nullable: true),
                    positions_unchanged = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_chart_imports", x => x.id);
                });

            migrationBuilder.EnableTenantRls("organization", "chart_imports");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "chart_imports",
                schema: "organization");
        }
    }
}
