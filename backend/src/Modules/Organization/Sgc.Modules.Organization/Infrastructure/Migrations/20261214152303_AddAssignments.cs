using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sgc.Shared.Infrastructure.Persistence;

#nullable disable

namespace Sgc.Modules.Organization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "assignments",
                schema: "organization",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_assignments", x => x.id);
                    table.CheckConstraint("ck_assignments_ends_after_start", "ends_at IS NULL OR ends_at >= starts_at");
                    table.ForeignKey(
                        name: "fk_assignments_positions_position_id",
                        column: x => x.position_id,
                        principalSchema: "organization",
                        principalTable: "positions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_assignments_position_id",
                schema: "organization",
                table: "assignments",
                column: "position_id");

            migrationBuilder.CreateIndex(
                name: "ix_assignments_tenant_id_user_id",
                schema: "organization",
                table: "assignments",
                columns: new[] { "tenant_id", "user_id" });

            // What backs the structure lock's rules without btree_gist: two assignments with no end always overlap, so a user has at most one
            // primary assignment, and holds a position once, among those with no end. Checked at commit, so that replacing a primary
            // assignment may insert the new one before it ends the old one.
            migrationBuilder.Sql(
                """
                ALTER TABLE organization.assignments ADD CONSTRAINT ex_assignments_one_open_primary
                    EXCLUDE USING btree (tenant_id WITH =, user_id WITH =) WHERE (kind = 'Primary' AND ends_at IS NULL)
                    DEFERRABLE INITIALLY DEFERRED;
                ALTER TABLE organization.assignments ADD CONSTRAINT ex_assignments_one_open_holding
                    EXCLUDE USING btree (tenant_id WITH =, user_id WITH =, position_id WITH =) WHERE (ends_at IS NULL)
                    DEFERRABLE INITIALLY DEFERRED;
                """);

            migrationBuilder.EnableTenantRls("organization", "assignments");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assignments",
                schema: "organization");
        }
    }
}
