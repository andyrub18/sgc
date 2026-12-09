using System;
using System.Net;
using Microsoft.EntityFrameworkCore.Migrations;
using Sgc.Shared.Infrastructure.Persistence;

#nullable disable

namespace Sgc.Modules.Audit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "audit");

            migrationBuilder.CreateTable(
                name: "entries",
                schema: "audit",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seq = table.Column<long>(type: "bigint", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_display = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    on_behalf_of_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    action = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    subject_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    subject_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    subject_display = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    data = table.Column<string>(type: "jsonb", nullable: false),
                    ip = table.Column<IPAddress>(type: "inet", nullable: true),
                    user_agent = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    correlation_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    prev_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    hash = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_entries", x => x.id);
                    table.CheckConstraint("ck_entries_data", "jsonb_typeof(data) = 'object'");
                    table.CheckConstraint("ck_entries_hash", "octet_length(hash) = 32");
                    table.CheckConstraint("ck_entries_prev_hash", "octet_length(prev_hash) = 32");
                    table.CheckConstraint("ck_entries_seq", "seq > 0");
                });

            migrationBuilder.CreateIndex(
                name: "ix_entries_tenant_id_seq",
                schema: "audit",
                table: "entries",
                columns: new[] { "tenant_id", "seq" },
                unique: true);

            // ADR-0005: each tenant's log is its own, as the query filter keeps it.
            migrationBuilder.EnableTenantRls("audit", "entries");

            // ADR-0014: the Host appends entries and reads them, and nothing more. Default privileges gave it UPDATE and DELETE too (never TRUNCATE),
            // and nothing gives them back once taken (DatabaseRolesTests).
            migrationBuilder.Sql($"REVOKE UPDATE, DELETE ON audit.entries FROM {DatabaseRoles.AppRole};");

            // ADR-0014: a trigger refuses changes too. Postgres checks rights before it fires triggers, so the REVOKE is what stops the Host;
            // this stops the roles that hold the rights, starting with the owner, sgc_migrator. A row trigger doesn't fire on TRUNCATE,
            // which would empty the chain in one statement, hence the statement trigger. Not SECURITY DEFINER (backend.md): it reads nothing.
            // The retention purge (Phase 5) runs as the owner and disables the row trigger inside its own transaction; the TRUNCATE trigger stays on.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION audit.reject_entry_change() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'audit.entries is append-only: % refused', TG_OP USING ERRCODE = 'restrict_violation';
                END;
                $$;
                """);
            migrationBuilder.Sql(
                "CREATE TRIGGER entries_append_only BEFORE UPDATE OR DELETE ON audit.entries FOR EACH ROW EXECUTE FUNCTION audit.reject_entry_change();");
            migrationBuilder.Sql(
                "CREATE TRIGGER entries_no_truncate BEFORE TRUNCATE ON audit.entries FOR EACH STATEMENT EXECUTE FUNCTION audit.reject_entry_change();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Dropping the table drops its triggers and its policy, and then nothing uses the function.
            migrationBuilder.DropTable(
                name: "entries",
                schema: "audit");

            migrationBuilder.Sql("DROP FUNCTION audit.reject_entry_change();");
        }
    }
}
