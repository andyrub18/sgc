using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sgc.Shared.Infrastructure.Persistence;

#nullable disable

namespace Sgc.Modules.Access.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "access");

            migrationBuilder.CreateTable(
                name: "roles",
                schema: "access",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    permissions = table.Column<string[]>(type: "text[]", nullable: false),
                    template_key = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_roles", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_roles_tenant_id_name_id",
                schema: "access",
                table: "roles",
                columns: new[] { "tenant_id", "name", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_roles_tenant_id_template_key",
                schema: "access",
                table: "roles",
                columns: new[] { "tenant_id", "template_key" },
                unique: true,
                filter: "template_key IS NOT NULL");

            // A name is unique in the tenant whatever the case of its ASCII letters, as Role.NameKey folds it: lower() under "C" lowers A-Z only,
            // whatever the database's own collation (owner's decision, 2026-12-15). RoleWrites.IsRoleNameTakenAsync queries the same expression.
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ix_roles_tenant_id_lower_name ON access.roles (tenant_id, lower(name COLLATE \"C\"));");

            migrationBuilder.EnableTenantRls("access", "roles");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "roles",
                schema: "access");
        }
    }
}
