using System.Security.Cryptography;

namespace Sgc.Modules.Audit.Domain;

/// <summary>
/// The hash chain of a tenant's audit log (ADR-0014): <c>hash = SHA-256(prev_hash ‖ canonical form of the entry)</c>, where the canonical form
/// (<see cref="AuditEntry.CanonicalForm"/>) covers every column but the two hashes, and the first entry's <c>prev_hash</c> is 32 zero bytes.
/// Editing an entry breaks its own hash, and removing one leaves a gap in <c>seq</c>.
/// </summary>
/// <remarks>
/// The hash has no secret (ADR-0014): whoever rewrites every entry from the changed one to the end, hashes included, or removes the last entries,
/// leaves a chain that verifies. Only a head noted down earlier shows it, which Phase 5 publishes elsewhere (external anchoring).
/// </remarks>
internal static class AuditChain
{
    /// <summary>The <c>prev_hash</c> of a tenant's first entry.</summary>
    public static ReadOnlySpan<byte> GenesisHash => new byte[AuditEntry.HashLength];

    /// <summary>The hash of an entry whose canonical form is <paramref name="canonicalForm"/>, after the entry whose hash is <paramref name="prevHash"/>.</summary>
    public static byte[] Hash(ReadOnlySpan<byte> prevHash, ReadOnlySpan<byte> canonicalForm)
    {
        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha256.AppendData(prevHash);
        sha256.AppendData(canonicalForm);
        return sha256.GetHashAndReset();
    }

    /// <summary>
    /// Checks a tenant's entries, read in <c>seq</c> order, and stops at the first broken link. Each entry must come right after the previous one
    /// (<c>seq</c> + 1, from 1), link to its hash, and have the hash of its own content.
    /// </summary>
    /// <remarks>
    /// An entry that can't even be read breaks the chain too, as a <see cref="AuditChainProblem.HashMismatch"/> right after the last intact entry:
    /// one whose id is the nil UUID, whose instant is beyond the year 9999, or whose address has a netmask, which <see cref="AuditEntry.Chain"/> never makes
    /// (<see cref="ArgumentException"/> or <see cref="InvalidCastException"/> while reading). Any other exception, such as a lost connection, goes up.
    /// </remarks>
    public static async Task<AuditChainVerification> VerifyAsync(IAsyncEnumerable<AuditEntry> entries, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entries);

        AuditLink? head = null;
        long verified = 0;
        await using var reader = entries.GetAsyncEnumerator(ct);
        while (true)
        {
            AuditEntry entry;
            try
            {
                if (!await reader.MoveNextAsync())
                {
                    break;
                }

                entry = reader.Current;
            }
            catch (Exception error) when (error is ArgumentException or InvalidCastException)
            {
                return new AuditChainVerification(verified, head, new AuditChainBreak((head?.Seq ?? 0) + 1, AuditChainProblem.HashMismatch));
            }

            var problem = Check(entry, head);
            if (problem is not null)
            {
                return new AuditChainVerification(verified, head, new AuditChainBreak(entry.Seq, problem.Value));
            }

            head = new AuditLink(entry.Seq, entry.Hash);
            verified++;
        }

        return new AuditChainVerification(verified, head, Break: null);
    }

    private static AuditChainProblem? Check(AuditEntry entry, AuditLink? previous)
    {
        if (entry.Seq != (previous?.Seq ?? 0) + 1)
        {
            return AuditChainProblem.SeqGap;
        }

        if (!entry.PrevHash.AsSpan().SequenceEqual(previous is null ? GenesisHash : previous.Hash))
        {
            return AuditChainProblem.PrevHashMismatch;
        }

        byte[] canonicalForm;
        try
        {
            canonicalForm = entry.CanonicalForm();
        }
        catch (ArgumentException error) when (error is not ArgumentOutOfRangeException)
        {
            // AuditEntry.Chain refuses what the canonical form can't write, such as data that isn't an object or a number beyond a double:
            // a stored entry that holds it was changed after the insert. An index out of range would be a bug of ours, not of the entry.
            return AuditChainProblem.HashMismatch;
        }

        return entry.Hash.AsSpan().SequenceEqual(Hash(entry.PrevHash, canonicalForm)) ? null : AuditChainProblem.HashMismatch;
    }
}

/// <summary>An entry's place in the chain: its <c>seq</c> and its hash, which the next entry links to.</summary>
internal sealed record AuditLink(long Seq, byte[] Hash);

/// <summary>What <see cref="AuditChain.VerifyAsync"/> found.</summary>
/// <param name="VerifiedEntries">How many entries are intact, from the first.</param>
/// <param name="Head">The last intact entry's link, or <see langword="null"/> when there's none.</param>
/// <param name="Break">The first broken link, or <see langword="null"/> when the whole chain is intact.</param>
internal sealed record AuditChainVerification(long VerifiedEntries, AuditLink? Head, AuditChainBreak? Break)
{
    public bool Intact => Break is null;
}

/// <summary>The first entry that breaks the chain, and how.</summary>
internal sealed record AuditChainBreak(long Seq, AuditChainProblem Problem);

/// <summary>How an entry breaks the chain, in the order they're checked.</summary>
internal enum AuditChainProblem
{
    /// <summary>Its <c>seq</c> isn't the previous entry's plus 1, or 1 for the first: an entry is missing, or a <c>seq</c> was changed.</summary>
    SeqGap,

    /// <summary>Its <c>prev_hash</c> isn't the previous entry's hash, or 32 zero bytes for the first.</summary>
    PrevHashMismatch,

    /// <summary>Its hash isn't the hash of its content, or it holds what no entry holds: it can't be read, or the canonical form refuses it.</summary>
    HashMismatch,
}
