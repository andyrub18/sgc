using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sgc.Shared.Infrastructure.Persistence;

#nullable disable

namespace Sgc.Modules.Access.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRoleAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "authz_version_seq",
                schema: "access");

            migrationBuilder.CreateTable(
                name: "authz_versions",
                schema: "access",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_authz_versions", x => x.tenant_id);
                });

            migrationBuilder.CreateTable(
                name: "role_assignments",
                schema: "access",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    principal_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    principal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    include_sub_units = table.Column<bool>(type: "boolean", nullable: false),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_role_assignments", x => x.id);
                    table.CheckConstraint("ck_role_assignments_sub_units_need_a_unit", "unit_id IS NOT NULL OR NOT include_sub_units");
                    table.CheckConstraint("ck_role_assignments_valid_to_after_valid_from", "valid_to IS NULL OR valid_to >= valid_from");
                    table.ForeignKey(
                        name: "fk_role_assignments_roles_role_id",
                        column: x => x.role_id,
                        principalSchema: "access",
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_role_assignments_role_id",
                schema: "access",
                table: "role_assignments",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "ix_role_assignments_tenant_id_principal_id_valid_from_id",
                schema: "access",
                table: "role_assignments",
                columns: new[] { "tenant_id", "principal_id", "valid_from", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_role_assignments_tenant_id_role_id_valid_from_id",
                schema: "access",
                table: "role_assignments",
                columns: new[] { "tenant_id", "role_id", "valid_from", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_role_assignments_tenant_id_unit_id_valid_from_id",
                schema: "access",
                table: "role_assignments",
                columns: new[] { "tenant_id", "unit_id", "valid_from", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_role_assignments_tenant_id_valid_from_id",
                schema: "access",
                table: "role_assignments",
                columns: new[] { "tenant_id", "valid_from", "id" });

            migrationBuilder.CreateIndex(
                name: "ux_role_assignments_one_open_grant",
                schema: "access",
                table: "role_assignments",
                columns: new[] { "tenant_id", "role_id", "principal_type", "principal_id", "unit_id", "include_sub_units" },
                unique: true,
                filter: "valid_to IS NULL")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.EnableTenantRls("access", "authz_versions");
            migrationBuilder.EnableTenantRls("access", "role_assignments");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "authz_versions",
                schema: "access");

            migrationBuilder.DropTable(
                name: "role_assignments",
                schema: "access");

            migrationBuilder.DropSequence(
                name: "authz_version_seq",
                schema: "access");
        }
    }
}
