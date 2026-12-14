using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sgc.Shared.Infrastructure.Persistence;

#nullable disable

namespace Sgc.Modules.Organization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAuthzVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "authz_version_seq",
                schema: "organization");

            migrationBuilder.CreateTable(
                name: "authz_versions",
                schema: "organization",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_authz_versions", x => x.tenant_id);
                });

            migrationBuilder.EnableTenantRls("organization", "authz_versions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "authz_versions",
                schema: "organization");

            migrationBuilder.DropSequence(
                name: "authz_version_seq",
                schema: "organization");
        }
    }
}
