using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sgc.Shared.Infrastructure.Persistence;

#nullable disable

namespace Sgc.Modules.Organization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOrgUnits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "organization");

            // The ltree column made EF Core add CREATE EXTENSION here, which is removed: the database's superuser creates extensions
            // (deploy/postgres/init/02-extensions.sql), never a migration.

            migrationBuilder.CreateTable(
                name: "org_units",
                schema: "organization",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    path = table.Column<string>(type: "ltree", nullable: false),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    status = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_org_units", x => x.id);
                    table.ForeignKey(
                        name: "fk_org_units_org_units_parent_id",
                        column: x => x.parent_id,
                        principalSchema: "organization",
                        principalTable: "org_units",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_org_units_parent_id",
                schema: "organization",
                table: "org_units",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "ix_org_units_path",
                schema: "organization",
                table: "org_units",
                column: "path")
                .Annotation("Npgsql:IndexMethod", "gist");

            // What EF Core can't model: an active unit's code is unique in its tenant, whatever the case. Archived units keep theirs,
            // which a new unit may take again.
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ix_org_units_tenant_id_lower_code ON organization.org_units (tenant_id, lower(code)) WHERE status = 'Active';");

            migrationBuilder.EnableTenantRls("organization", "org_units");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "org_units",
                schema: "organization");
        }
    }
}
