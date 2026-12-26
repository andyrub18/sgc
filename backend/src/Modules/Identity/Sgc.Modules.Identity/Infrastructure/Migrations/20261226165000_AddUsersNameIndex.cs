using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgc.Modules.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddUsersNameIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_users_tenant_id_display_name_id",
                schema: "identity",
                table: "users",
                columns: new[] { "tenant_id", "display_name", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_users_tenant_id_display_name_id",
                schema: "identity",
                table: "users");
        }
    }
}
