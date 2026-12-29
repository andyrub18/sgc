using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgc.Modules.Access.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RoleConcurrencyToken : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "access",
                table: "roles",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "access",
                table: "roles");
        }
    }
}
