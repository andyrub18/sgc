using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Audit.Infrastructure;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Audit.Features.AppendFact;

/// <summary>
/// Appends an audit fact to its tenant's hash chain (ADR-0014, ADR-0022, ADR-0023), once: a fact delivered again changes nothing.
/// <see cref="AuditFactHandler"/> hands it every audited event, in the tenant and with the request's origin the event was saved with.
/// </summary>
/// <remarks>
/// A fact that can never be appended goes to the dead letters without retries (<see cref="UnprocessableMessageException"/>):
/// one handled without a tenant or in another tenant than the one it's about, one without an id, one whose description throws when read,
/// and one that the chain refuses (an action, subject type or subject id longer than its column, an empty actor, details that aren't a JSON object
/// or that the canonical form refuses). Any other failure, such as a lost connection, is retried. Neither the log nor the exception carries
/// more than the fact's id, its action and the reason: an inner exception's message could quote the details.
/// </remarks>
internal sealed partial class AppendAuditFact(
    AuditDbContext db,
    ITenantContext tenantContext,
    IRequestOrigin origin,
    IIdentityQueries identity,
    TimeProvider clock,
    ILogger<AppendAuditFact> logger)
{
    public async Task HandleAsync(IAuditFact fact, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(fact);
        var described = Describe(fact);
        var tenant = TenantOf(described);
        var actorDisplay = described.Actor is { } actor ? await identity.FindDisplayNameAsync(actor, ct) : null;

        // Appends are serialized per tenant (ADR-0014). Under READ COMMITTED, each statement sees what was committed when it started,
        // so the queries after the lock see the previous append. A snapshot taken earlier (REPEATABLE READ) would miss it, and number two entries the same.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({LockKey(tenant)}, 0))", ct);

        var id = AuditEntryId.From(described.FactId);
        var appended = await db.Entries
            .Where(entry => entry.Id == id)
            .Select(entry => new { entry.Action, entry.OccurredAt })
            .FirstOrDefaultAsync(ct);
        if (appended is not null)
        {
            // Delivered again: the first delivery appended it. A copy of an event made with `with` keeps its FactId too, and is lost here.
            if (!string.Equals(appended.Action, described.Action, StringComparison.Ordinal)
                || appended.OccurredAt != AuditEntry.AsStored(described.OccurredAt))
            {
                LogFactIdReused(described.FactId, described.Action);
            }

            return;
        }

        var previous = await db.Entries
            .OrderByDescending(entry => entry.Seq)
            .Select(entry => new AuditLink(entry.Seq, entry.Hash))
            .FirstOrDefaultAsync(ct);

        AuditEntry entry;
        try
        {
            // The action and the subject's type and id are keys the code defines: cut, they'd name something else, so the chain refuses them.
            // Names and the user agent are cut to fit (ADR-0023).
            entry = AuditEntry.Chain(
                previous,
                id,
                tenant,
                described.OccurredAt,
                clock.GetUtcNow(),
                described.Action,
                described.Data,
                described.Actor,
                Fit(actorDisplay, AuditEntry.ActorDisplayMaxLength),
                described.OnBehalfOf,
                described.Subject?.Type,
                described.Subject?.Id,
                Fit(described.Subject?.Display, AuditEntry.SubjectDisplayMaxLength),
                origin.IpAddress,
                Fit(origin.UserAgent, AuditEntry.UserAgentMaxLength),
                Fit(origin.CorrelationId, AuditEntry.CorrelationIdMaxLength));
        }
        catch (ArgumentException error)
        {
            throw Refuse(described.FactId, described.Action, $"the chain refuses it ({error.GetType().Name} on {error.ParamName})");
        }

        db.Entries.Add(entry);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// <paramref name="value"/> without NUL characters, which Postgres refuses, and cut to <paramref name="maxLength"/> UTF-16 code units,
    /// never inside a surrogate pair: the audit log keeps what fits rather than lose the fact (ADR-0023).
    /// </summary>
    internal static string? Fit(string? value, int maxLength)
    {
        if (value is null)
        {
            return null;
        }

        var clean = value.Replace("\0", "", StringComparison.Ordinal);
        if (clean.Length <= maxLength)
        {
            return clean;
        }

        return clean[..(char.IsHighSurrogate(clean[maxLength - 1]) ? maxLength - 1 : maxLength)];
    }

    // ADR-0014's lock: hashtextextended('audit:' || tenant_id, 0), with the tenant id as Postgres writes a uuid.
    private static string LockKey(TenantId tenant) => $"audit:{tenant.Value:D}";

    // Every member, read once. They depend on the message alone, so whatever one throws, such as a property of an event read back without it,
    // it would throw on every attempt.
    private Described Describe(IAuditFact fact)
    {
        var factId = fact.FactId;
        if (factId == Guid.Empty)
        {
            throw Refuse(factId, action: null, "it has no id");
        }

        string action;
        AuditSubject? subject;
        UserId? actor;
        UserId? onBehalfOf;
        DateTimeOffset occurredAt;
        TenantId? concernedTenant;
        try
        {
            action = fact.Action;
            subject = fact.Subject;
            actor = fact.Actor;
            onBehalfOf = fact.OnBehalfOf;
            occurredAt = fact.OccurredAt;
            concernedTenant = fact.ConcernedTenant;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw Refuse(factId, action: null, $"reading its description throws {error.GetType().Name}");
        }

        string data;
        try
        {
            data = AuditData.Serialize(fact.Data);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw Refuse(factId, action, $"its details can't be written as a JSON object ({error.GetType().Name})");
        }

        return new Described(factId, action, subject, data, actor, onBehalfOf, occurredAt, concernedTenant);
    }

    private TenantId TenantOf(Described fact)
    {
        if (!tenantContext.HasTenant)
        {
            throw Refuse(fact.FactId, fact.Action, "it was published without a tenant");
        }

        if (fact.ConcernedTenant is { } concerned && concerned != tenantContext.TenantId)
        {
            throw Refuse(fact.FactId, fact.Action, "it's about another tenant than the one it was published in");
        }

        return tenantContext.TenantId;
    }

    private UnprocessableMessageException Refuse(Guid factId, string? action, string reason)
    {
        LogRefused(factId, action, reason);
        return new UnprocessableMessageException($"Audit fact {factId} ({action}) can't be appended: {reason}.");
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Audit fact {FactId} ({Action}) can't be appended, so it goes to the dead letters: {Reason}.")]
    private partial void LogRefused(Guid factId, string? action, string reason);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Audit fact {FactId} ({Action}) isn't appended: an entry with its id holds another action or time. A copy of an event made with `with` keeps its FactId.")]
    private partial void LogFactIdReused(Guid factId, string action);

    /// <summary>What the fact says, as read once.</summary>
    private sealed record Described(
        Guid FactId,
        string Action,
        AuditSubject? Subject,
        string Data,
        UserId? Actor,
        UserId? OnBehalfOf,
        DateTimeOffset OccurredAt,
        TenantId? ConcernedTenant);
}
