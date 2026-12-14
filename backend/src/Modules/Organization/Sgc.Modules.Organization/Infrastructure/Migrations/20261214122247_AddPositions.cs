using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Sgc.Shared.Infrastructure.Persistence;

#nullable disable

namespace Sgc.Modules.Organization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPositions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "head_position_id",
                schema: "organization",
                table: "org_units",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "positions",
                schema: "organization",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    reports_to_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_positions", x => x.id);
                    table.ForeignKey(
                        name: "fk_positions_org_units_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "organization",
                        principalTable: "org_units",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_positions_positions_reports_to_id",
                        column: x => x.reports_to_id,
                        principalSchema: "organization",
                        principalTable: "positions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_org_units_head_position_id",
                schema: "organization",
                table: "org_units",
                column: "head_position_id");

            migrationBuilder.CreateIndex(
                name: "ix_positions_reports_to_id",
                schema: "organization",
                table: "positions",
                column: "reports_to_id");

            migrationBuilder.CreateIndex(
                name: "ix_positions_unit_id",
                schema: "organization",
                table: "positions",
                column: "unit_id");

            migrationBuilder.AddForeignKey(
                name: "fk_org_units_positions_head_position_id",
                schema: "organization",
                table: "org_units",
                column: "head_position_id",
                principalSchema: "organization",
                principalTable: "positions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // What EF Core can't model: an active position's code is unique in its tenant, whatever the case. Archived positions keep theirs,
            // which a new position may take again.
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ix_positions_tenant_id_lower_code ON organization.positions (tenant_id, lower(code)) WHERE status = 'Active';");

            migrationBuilder.EnableTenantRls("organization", "positions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_org_units_positions_head_position_id",
                schema: "organization",
                table: "org_units");

            migrationBuilder.DropTable(
                name: "positions",
                schema: "organization");

            migrationBuilder.DropIndex(
                name: "ix_org_units_head_position_id",
                schema: "organization",
                table: "org_units");

            migrationBuilder.DropColumn(
                name: "head_position_id",
                schema: "organization",
                table: "org_units");
        }
    }
}
