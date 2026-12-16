using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgc.Modules.Access.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The module's schema, before its first table (Phase 1 task C1; roles come with C2). EF Core generates nothing for a model
            // without an entity, and creating the migrations history would create the schema anyway: this says so.
            migrationBuilder.EnsureSchema(
                name: "access");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
