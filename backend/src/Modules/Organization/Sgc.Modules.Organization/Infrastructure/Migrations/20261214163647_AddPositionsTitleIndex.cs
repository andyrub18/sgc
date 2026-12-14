using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgc.Modules.Organization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPositionsTitleIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_positions_tenant_id_title_id",
                schema: "organization",
                table: "positions",
                columns: new[] { "tenant_id", "title", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_positions_tenant_id_title_id",
                schema: "organization",
                table: "positions");
        }
    }
}
