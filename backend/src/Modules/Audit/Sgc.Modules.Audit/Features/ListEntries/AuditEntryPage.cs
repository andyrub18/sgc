using System.Text.Json.Nodes;
using Sgc.Modules.Audit.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Audit.Features.ListEntries;

/// <summary>A page of the tenant's audit log, newest entry first.</summary>
/// <param name="Items">The page's entries, at most the request's page size.</param>
/// <param name="NextCursor">Pass it as <c>cursor</c> to read the next page; <see langword="null"/> on the last page.</param>
internal sealed record AuditEntryPage(IReadOnlyList<AuditEntryResponse> Items, string? NextCursor);

/// <summary>One entry of the audit log: who did what, to what, when, and from where.</summary>
/// <param name="Seq">Its position in the tenant's chain, from 1, in the order entries were appended.</param>
/// <param name="Id">The entry's id, which is the id of the fact it records.</param>
/// <param name="OccurredAt">When it happened.</param>
/// <param name="RecordedAt">When the log recorded it, a little later.</param>
/// <param name="Action">What happened, as <c>&lt;module&gt;.&lt;resource&gt;.&lt;verb&gt;</c>, such as <c>tenancy.branding.changed</c>.</param>
/// <param name="ActorUserId">The user who did it, or <see langword="null"/> for the system itself.</param>
/// <param name="ActorDisplay">The actor's name when it happened.</param>
/// <param name="OnBehalfOfUserId">The user the actor acted for, through a delegation.</param>
/// <param name="SubjectType">The kind of thing it happened to, such as <c>tenant</c>.</param>
/// <param name="SubjectId">The id of the thing it happened to.</param>
/// <param name="SubjectDisplay">The subject's name when it happened.</param>
/// <param name="Data">The details, a JSON object whose members depend on the action: <c>{}</c> when there are none. Up to 64 levels deep.</param>
/// <param name="Ip">The address the request came from, when a request caused it.</param>
/// <param name="UserAgent">The browser or client that sent that request.</param>
/// <param name="CorrelationId">The trace id of that request, which links the entry to its logs.</param>
internal sealed record AuditEntryResponse(
    long Seq,
    AuditEntryId Id,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt,
    string Action,
    UserId? ActorUserId,
    string? ActorDisplay,
    UserId? OnBehalfOfUserId,
    string? SubjectType,
    string? SubjectId,
    string? SubjectDisplay,
    JsonObject Data,
    string? Ip,
    string? UserAgent,
    string? CorrelationId);
