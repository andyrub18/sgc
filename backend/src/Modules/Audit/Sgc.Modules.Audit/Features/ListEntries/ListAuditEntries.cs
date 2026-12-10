using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Audit.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Audit.Features.ListEntries;

/// <summary>
/// <c>GET /api/v1/audit/entries</c>: the request's tenant's audit log, newest entry first, a page at a time (ADR-0014, task F4).
/// Reading it isn't audited itself (ADR-0014).
/// </summary>
/// <remarks>
/// Keyset paging, as every list of SGC (<c>.claude/rules/backend.md</c>, Lists): the response's <c>nextCursor</c>, passed back as <c>cursor</c>,
/// gives the next page, and it's <see langword="null"/> on the last one. An entry appended meanwhile never shifts a page: it comes before the first.
/// </remarks>
internal static partial class ListAuditEntries
{
    public const int DefaultPageSize = 50;

    public const int MaxPageSize = 100;

    /// <summary>How many actions one request may ask for.</summary>
    public const int MaxActions = 20;

    /// <summary>Long enough for the longest instant the pattern accepts, with seven decimals and an offset.</summary>
    public const int InstantMaxLength = 33;

    /// <summary>A <c>seq</c>, which is a positive <see cref="long"/>.</summary>
    public const int CursorMaxLength = 19;

    public static RouteGroupBuilder MapListEntries(this RouteGroupBuilder audit)
    {
        // PHASE-1: require the permission at Tenant scope (Access module). RequirePermission accepts it in any scope (ADR-0007), and entries
        // belong to no org unit: an Auditor assigned on one unit mustn't read the whole tenant's log.
        audit.MapGet("/entries", HandleAsync)
            .RequirePermission(AuditPermissions.Read)
            .WithName("ListAuditEntries")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return audit;
    }

    /// <summary>
    /// An instant with its offset, as ISO 8601 writes it: <c>2026-12-09T15:30:00Z</c>, <c>2026-12-09T10:30:00.5-05:00</c>.
    /// A date alone, or a time without an offset, would mean another instant in each time zone.
    /// </summary>
    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,7})?(Z|[+-][0-9]{2}:[0-9]{2})$", RegexOptions.CultureInvariant)]
    public static partial Regex InstantPattern();

    /// <summary>Reads an instant that <see cref="InstantPattern"/> accepts. A date that doesn't exist, such as February 30, isn't one.</summary>
    public static bool TryParseInstant(string text, out DateTimeOffset instant) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out instant);

    /// <summary>Reads a cursor: the <c>seq</c> of the previous page's last entry, in decimal digits without a sign or leading zeros.</summary>
    public static bool TryParseCursor(string text, out long seq)
    {
        seq = 0;
        return text.Length is > 0 and <= CursorMaxLength
            && CursorPattern().IsMatch(text)
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out seq);
    }

    [GeneratedRegex("^[1-9][0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CursorPattern();

    private static async Task<Results<Ok<AuditEntryPage>, ProblemHttpResult>> HandleAsync(
        [AsParameters] ListAuditEntriesRequest request, AuditDbContext db, CancellationToken ct)
    {
        // The validator accepted the request, so every value it holds reads.
        var pageSize = request.PageSize ?? DefaultPageSize;

        // The query filter and row-level security keep it to the request's tenant (ADR-0005).
        var entries = db.Entries.AsNoTracking();
        if (request.Cursor is { } cursor)
        {
            _ = TryParseCursor(cursor, out var before);
            entries = entries.Where(entry => entry.Seq < before);
        }

        if (request.Action is { Length: > 0 } actions)
        {
            entries = entries.Where(entry => actions.Contains(entry.Action));
        }

        if (request.From is { } fromText)
        {
            var from = Bound(fromText);
            entries = entries.Where(entry => entry.OccurredAt >= from);
        }

        if (request.To is { } toText)
        {
            var to = Bound(toText);
            entries = entries.Where(entry => entry.OccurredAt < to);
        }

        try
        {
            // One more than the page, to know whether another page follows. Neither the tenant nor the hashes are read.
            var page = await entries
                .OrderByDescending(entry => entry.Seq)
                .Take(pageSize + 1)
                .Select(entry => new AuditEntryResponse(
                    entry.Seq,
                    entry.Id,
                    entry.OccurredAt,
                    entry.RecordedAt,
                    entry.Action,
                    entry.ActorUserId,
                    entry.ActorDisplay,
                    entry.OnBehalfOfUserId,
                    entry.SubjectType,
                    entry.SubjectId,
                    entry.SubjectDisplay,
                    Details(entry.Data),
                    Text(entry.Ip),
                    entry.UserAgent,
                    entry.CorrelationId))
                .ToListAsync(ct);

            var nextCursor = page.Count > pageSize ? page[pageSize - 1].Seq.ToString(CultureInfo.InvariantCulture) : null;
            return TypedResults.Ok(new AuditEntryPage([.. page.Take(pageSize)], nextCursor));
        }
        catch (Exception error) when (error is ArgumentException or InvalidCastException or JsonException)
        {
            // An entry no appender makes, which verify reports as a broken link (AuditChain.VerifyAsync): a nil id, an instant beyond the year 9999,
            // an address with a netmask, or details that aren't a JSON object or are nested deeper than a fact's can be (64 levels).
            // The look-ahead row is read too, so such an entry fails the page before its own.
            return AuditErrors.EntriesUnreadable.ToProblem();
        }
    }

    // Postgres keeps whole microseconds, and Npgsql would cut a finer bound. Rounded up instead, a bound keeps its meaning: no entry falls between
    // two microseconds, so "at or after" and "before" 12:00:00.0000001 are "at or after" and "before" 12:00:00.000001. The last microsecond .NET holds
    // can't be rounded up, and no entry follows it.
    private static DateTimeOffset Bound(string text)
    {
        _ = TryParseInstant(text, out var instant);
        var utc = instant.ToUniversalTime();
        var rest = utc.Ticks % TimeSpan.TicksPerMicrosecond;
        if (rest == 0)
        {
            return utc;
        }

        var missing = TimeSpan.TicksPerMicrosecond - rest;
        return utc.Ticks <= DateTimeOffset.MaxValue.Ticks - missing ? utc.AddTicks(missing) : DateTimeOffset.MaxValue;
    }

    // jsonb holds only valid JSON, and a check constraint keeps it to an object: a row without one was changed behind the application's back.
    private static JsonObject Details(string data) =>
        JsonNode.Parse(data) as JsonObject ?? throw new InvalidCastException("An audit entry's data isn't a JSON object, which no entry holds.");

    private static string? Text(IPAddress? address) => address?.ToString();
}
