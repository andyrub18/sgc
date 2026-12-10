using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Audit.Infrastructure;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Audit.Features.VerifyChain;

/// <summary>
/// <c>GET /api/v1/audit/verify</c>: recomputes the request's tenant's audit chain and reports the first broken link (ADR-0014).
/// A broken chain is still a 200: the check itself succeeded.
/// </summary>
internal static class VerifyChain
{
    public static RouteGroupBuilder MapVerifyChain(this RouteGroupBuilder audit)
    {
        // PHASE-1: require the permission at Tenant scope (Access module). RequirePermission accepts it in any scope (ADR-0007),
        // and the chain is the whole tenant's.
        audit.MapGet("/verify", HandleAsync)
            .RequirePermission(AuditPermissions.Verify)
            .WithName("VerifyAuditChain")
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return audit;
    }

    private static async Task<Ok<AuditChainResponse>> HandleAsync(AuditDbContext db, CancellationToken ct)
    {
        // The query filter and row-level security keep it to the request's tenant (ADR-0005). The entries are read one at a time, in chain order.
        var entries = db.Entries.AsNoTracking().OrderBy(entry => entry.Seq).AsAsyncEnumerable();
        return TypedResults.Ok(AuditChainResponse.From(await AuditChain.VerifyAsync(entries, ct)));
    }
}

/// <summary>The result of checking the tenant's audit chain, from its first entry.</summary>
/// <param name="Intact">Whether every entry is intact.</param>
/// <param name="VerifiedEntries">How many entries are intact, from the first.</param>
/// <param name="Head">
/// The last intact entry, or <see langword="null"/> when there's none. Noted down while the chain is intact, it shows later whether entries up to it
/// were rewritten, hashes included, or removed from the end, which the chain alone can't show (ADR-0014).
/// </param>
/// <param name="BrokenLink">The first entry that breaks the chain, or <see langword="null"/> when it's intact.</param>
internal sealed record AuditChainResponse(bool Intact, long VerifiedEntries, AuditLinkResponse? Head, BrokenLinkResponse? BrokenLink)
{
    public static AuditChainResponse From(AuditChainVerification verification) =>
        new(
            verification.Intact,
            verification.VerifiedEntries,
            verification.Head is { } head ? new AuditLinkResponse(head.Seq, Convert.ToHexStringLower(head.Hash)) : null,
            verification.Break is { } broken ? new BrokenLinkResponse(broken.Seq, Code(broken.Problem)) : null);

    private static string Code(AuditChainProblem problem) => problem switch
    {
        AuditChainProblem.SeqGap => "seq_gap",
        AuditChainProblem.PrevHashMismatch => "prev_hash_mismatch",
        AuditChainProblem.HashMismatch => "hash_mismatch",
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, "Unknown chain problem."),
    };
}

/// <summary>An entry's place in the chain.</summary>
/// <param name="Seq">Its position in the tenant's chain, from 1.</param>
/// <param name="Hash">Its SHA-256 hash, in lowercase hexadecimal.</param>
internal sealed record AuditLinkResponse(long Seq, string Hash);

/// <summary>The first entry that breaks the chain.</summary>
/// <param name="Seq">Its position in the tenant's chain.</param>
/// <param name="Problem">
/// <c>seq_gap</c>: its <c>seq</c> isn't the previous entry's plus 1, or 1 for the first. <c>prev_hash_mismatch</c>: its <c>prev_hash</c> isn't
/// the previous entry's hash, or 32 zero bytes for the first. <c>hash_mismatch</c>: its hash isn't the hash of its content, or it holds what no entry holds.
/// </param>
internal sealed record BrokenLinkResponse(long Seq, string Problem);
