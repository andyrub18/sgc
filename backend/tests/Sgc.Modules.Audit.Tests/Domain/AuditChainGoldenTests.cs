using System.Security.Cryptography;
using System.Text;
using Sgc.Modules.Audit.Domain;

namespace Sgc.Modules.Audit.Tests.Domain;

/// <summary>
/// The canonical form and the hashes are frozen (ADR-0014): entries hashed today must verify for as long as they're kept, so any change to how
/// an entry is serialized or hashed fails here. <c>Golden/entries.jsonl</c> holds the canonical form of each <see cref="GoldenChain"/> entry, one per line
/// (canonical JSON has no line break), and <c>Golden/chain.txt</c> each entry's <c>seq</c>, <c>prev_hash</c> and <c>hash</c> in hexadecimal.
/// No test writes these files: a failure here means the code changed, never the files.
/// </summary>
public sealed class AuditChainGoldenTests
{
    private static readonly string _golden = Path.Combine(AppContext.BaseDirectory, "Golden");

    [Fact]
    public void EachEntry_HasTheCanonicalFormOfTheGoldenFile()
    {
        var expected = GoldenLines("entries.jsonl");
        var entries = GoldenChain.Entries();

        Assert.Equal(expected.Count, entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            Assert.Equal(expected[i], Encoding.UTF8.GetString(entries[i].CanonicalForm()));
        }
    }

    [Fact]
    public void EachEntry_HasTheHashesOfTheGoldenFile()
    {
        var expected = GoldenLines("chain.txt");

        Assert.Equal(expected, GoldenChain.Entries().Select(entry => $"{entry.Seq} {Convert.ToHexStringLower(entry.PrevHash)} {Convert.ToHexStringLower(entry.Hash)}"));
    }

    [Fact]
    public void TheGoldenFiles_AgreeWithEachOther_WithoutTheModulesCode()
    {
        // ADR-0014's formula, from the files alone: hash = SHA-256(prev_hash ‖ canonical form), from 32 zero bytes.
        var canonical = GoldenLines("entries.jsonl");
        var chain = GoldenLines("chain.txt").Select(line => line.Split(' ')).ToList();
        var previous = new byte[32];

        Assert.Equal(canonical.Count, chain.Count);
        for (var i = 0; i < chain.Count; i++)
        {
            Assert.Equal((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), chain[i][0]);
            Assert.Equal(Convert.ToHexStringLower(previous), chain[i][1]);
            previous = SHA256.HashData([.. previous, .. Encoding.UTF8.GetBytes(canonical[i])]);
            Assert.Equal(Convert.ToHexStringLower(previous), chain[i][2]);
        }
    }

    [Fact]
    public async Task TheGoldenChain_Verifies()
    {
        var verification = await AuditChain.VerifyAsync(GoldenChain.Entries().ToAsyncEnumerable(), TestContext.Current.CancellationToken);

        Assert.True(verification.Intact);
        Assert.Equal(GoldenLines("chain.txt")[^1].Split(' ')[2], Convert.ToHexStringLower(verification.Head!.Hash));
    }

    // Each line ends with a line feed, the last one included. The bytes are read as they are: no byte order mark, no carriage return.
    private static List<string> GoldenLines(string file)
    {
        var bytes = File.ReadAllBytes(Path.Combine(_golden, file));
        Assert.False(bytes.AsSpan().StartsWith((byte[])[0xEF, 0xBB, 0xBF]), $"{file} starts with a byte order mark.");
        Assert.DoesNotContain((byte)'\r', bytes);
        var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        return [.. text[..^1].Split('\n')];
    }
}
