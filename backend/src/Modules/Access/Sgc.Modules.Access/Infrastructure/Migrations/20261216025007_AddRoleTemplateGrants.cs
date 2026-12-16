using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sgc.Shared.Infrastructure.Persistence;

#nullable disable

namespace Sgc.Modules.Access.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRoleTemplateGrants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "role_template_grants",
                schema: "access",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_key = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    permissions = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_role_template_grants", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_role_template_grants_tenant_id_template_key",
                schema: "access",
                table: "role_template_grants",
                columns: new[] { "tenant_id", "template_key" },
                unique: true);

            migrationBuilder.EnableTenantRls("access", "role_template_grants");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "role_template_grants",
                schema: "access");
        }
    }
}
