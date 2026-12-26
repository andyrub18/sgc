using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgc.Modules.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddUsersInvitationDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "invitation_email_sent_at",
                schema: "identity",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "invitation_requested_at",
                schema: "identity",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "invitation_email_sent_at",
                schema: "identity",
                table: "users");

            migrationBuilder.DropColumn(
                name: "invitation_requested_at",
                schema: "identity",
                table: "users");
        }
    }
}
