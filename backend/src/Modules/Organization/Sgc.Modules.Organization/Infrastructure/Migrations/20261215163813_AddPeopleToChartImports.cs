using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgc.Modules.Organization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPeopleToChartImports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "people_created",
                schema: "organization",
                table: "chart_imports",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "people_sha256",
                schema: "organization",
                table: "chart_imports",
                type: "character(64)",
                fixedLength: true,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "people_unchanged",
                schema: "organization",
                table: "chart_imports",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "people_updated",
                schema: "organization",
                table: "chart_imports",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "people_created",
                schema: "organization",
                table: "chart_imports");

            migrationBuilder.DropColumn(
                name: "people_sha256",
                schema: "organization",
                table: "chart_imports");

            migrationBuilder.DropColumn(
                name: "people_unchanged",
                schema: "organization",
                table: "chart_imports");

            migrationBuilder.DropColumn(
                name: "people_updated",
                schema: "organization",
                table: "chart_imports");
        }
    }
}
