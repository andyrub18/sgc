using System.Reflection;
using Sgc.Modules.Audit.Domain;

namespace Sgc.Modules.Audit.Tests.Domain;

/// <summary>Verifying a tenant's chain (ADR-0014, task F3): the first broken link, and how it's broken.</summary>
public sealed class AuditChainTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnEmptyChain_IsIntact()
    {
        var verification = await VerifyAsync([]);

        Assert.Equal((true, 0L, null, null), (verification.Intact, verification.VerifiedEntries, verification.Head, verification.Break));
    }

    [Fact]
    public async Task AnIntactChain_EndsAtItsLastEntry()
    {
        var entries = GoldenChain.Entries();

        var verification = await VerifyAsync(entries);

        Assert.True(verification.Intact);
        Assert.Equal(5, verification.VerifiedEntries);
        Assert.Equal((5L, entries[^1].Hash), (verification.Head?.Seq, verification.Head?.Hash));
    }

    [Fact]
    public async Task ARemovedEntry_LeavesAGap()
    {
        var entries = GoldenChain.Entries();

        var verification = await VerifyAsync([entries[0], entries[1], entries[3], entries[4]]);

        Assert.Equal(new AuditChainBreak(4, AuditChainProblem.SeqGap), verification.Break);
        Assert.Equal((2L, 2L), (verification.VerifiedEntries, verification.Head?.Seq));
    }

    [Fact]
    public async Task ARemovedFirstEntry_LeavesAGap()
    {
        var entries = GoldenChain.Entries();

        var verification = await VerifyAsync(entries.Skip(1));

        Assert.Equal(new AuditChainBreak(2, AuditChainProblem.SeqGap), verification.Break);
        Assert.Equal((0L, null), (verification.VerifiedEntries, verification.Head));
    }

    [Fact]
    public async Task AChangedEntry_BreaksItsOwnHash()
    {
        var entries = GoldenChain.Entries();
        Set(entries[2], nameof(AuditEntry.Action), "documents.review.skipped");

        var verification = await VerifyAsync(entries);

        Assert.Equal(new AuditChainBreak(3, AuditChainProblem.HashMismatch), verification.Break);
        Assert.Equal(2, verification.VerifiedEntries);
    }

    [Theory]
    [InlineData("""{"count":2.0000000000000001}""")] // the same double as 2: only the exact digits tell it from {"count":2}
    [InlineData("""{"count":1e400}""")] // beyond a double, which the canonical form can't write
    [InlineData("[]")] // not an object
    public async Task AnEntryChangedToDetailsTheChainNeverHolds_BreaksItsOwnHash(string data)
    {
        var entries = GoldenChain.Entries();
        var changed = AuditEntry.Chain(
            new AuditLink(entries[1].Seq, entries[1].Hash), entries[2].Id, GoldenChain.Tenant, entries[2].OccurredAt, entries[2].RecordedAt,
            "a.b.c", """{"count":2}""");
        Set(changed, nameof(AuditEntry.Data), data);

        var verification = await VerifyAsync([entries[0], entries[1], changed]);

        Assert.Equal(new AuditChainBreak(3, AuditChainProblem.HashMismatch), verification.Break);
        Assert.Equal(2, verification.VerifiedEntries);
    }

    [Theory]
    [InlineData(typeof(ArgumentOutOfRangeException))] // an id type refuses the nil UUID
    [InlineData(typeof(InvalidCastException))] // Npgsql refuses an instant beyond the year 9999
    public async Task AnEntryThatCantBeRead_BreaksTheChainRightAfterTheLastIntactEntry(Type error)
    {
        var entries = GoldenChain.Entries();

        var verification = await AuditChain.VerifyAsync(ThenThrow(entries.Take(2), (Exception)Activator.CreateInstance(error)!), Ct);

        Assert.Equal(new AuditChainBreak(3, AuditChainProblem.HashMismatch), verification.Break);
        Assert.Equal((2L, 2L), (verification.VerifiedEntries, verification.Head?.Seq));
    }

    [Fact]
    public async Task AnyOtherFailureWhileReading_GoesUp()
    {
        var entries = GoldenChain.Entries();

        await Assert.ThrowsAsync<TimeoutException>(() => AuditChain.VerifyAsync(ThenThrow(entries.Take(2), new TimeoutException()), Ct));
    }

    [Fact]
    public async Task AChangedEntryWhoseHashWasComputedAgain_BreaksTheNextLink()
    {
        var entries = GoldenChain.Entries();
        var replaced = AuditEntry.Chain(
            new AuditLink(entries[1].Seq, entries[1].Hash), entries[2].Id, GoldenChain.Tenant, entries[2].OccurredAt, entries[2].RecordedAt,
            "documents.review.skipped", "{}");

        var verification = await VerifyAsync([entries[0], entries[1], replaced, entries[3], entries[4]]);

        Assert.Equal(new AuditChainBreak(4, AuditChainProblem.PrevHashMismatch), verification.Break);
        Assert.Equal((3L, replaced.Hash), (verification.Head?.Seq, verification.Head?.Hash));
    }

    [Fact]
    public async Task AFirstEntryThatDoesntLinkToZeroBytes_IsBroken()
    {
        var entries = GoldenChain.Entries();
        Set(entries[0], nameof(AuditEntry.PrevHash), Enumerable.Repeat((byte)1, 32).ToArray());

        var verification = await VerifyAsync(entries);

        Assert.Equal(new AuditChainBreak(1, AuditChainProblem.PrevHashMismatch), verification.Break);
    }

    private static Task<AuditChainVerification> VerifyAsync(IEnumerable<AuditEntry> entries) => AuditChain.VerifyAsync(entries.ToAsyncEnumerable(), Ct);

    // Stands for reading rows until one can't be read.
    private static async IAsyncEnumerable<AuditEntry> ThenThrow(IEnumerable<AuditEntry> entries, Exception error)
    {
        foreach (var entry in entries)
        {
            yield return entry;
        }

        await Task.Yield();
        throw error;
    }

    // Stands for an edit made in the database behind the application's back: entries have no setter.
    private static void Set(AuditEntry entry, string property, object value) =>
        typeof(AuditEntry).GetProperty(property, BindingFlags.Instance | BindingFlags.Public)!.SetValue(entry, value);
}
