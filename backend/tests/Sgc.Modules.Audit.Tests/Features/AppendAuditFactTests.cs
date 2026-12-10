using Sgc.Modules.Audit.Features.AppendFact;

namespace Sgc.Modules.Audit.Tests.Features;

/// <summary>What the appender does to a string before the chain hashes it (task F2b, ADR-0023). Appending itself is tested against Postgres.</summary>
public sealed class AppendAuditFactTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("abc", "abc")]
    [InlineData("abcde", "abcde")]
    [InlineData("abcdef", "abcde")]
    [InlineData("a\0b\0c", "abc")]
    [InlineData("ab\0cdef", "abcde")] // NUL characters go before the cut
    public void Fit_RemovesNulCharacters_ThenCutsToTheColumn(string? value, string? expected)
    {
        Assert.Equal(expected, AppendAuditFact.Fit(value, 5));
    }

    [Fact]
    public void Fit_NeverCutsInsideASurrogatePair()
    {
        var grinning = char.ConvertFromUtf32(0x1F600); // two UTF-16 code units

        Assert.Equal("abcd", AppendAuditFact.Fit("abcd" + grinning, 5));
        Assert.Equal("abc" + grinning, AppendAuditFact.Fit("abc" + grinning + "e", 5));
    }
}
