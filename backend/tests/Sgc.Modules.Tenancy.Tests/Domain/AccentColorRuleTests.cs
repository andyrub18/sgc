using Sgc.Modules.Tenancy.Domain;

namespace Sgc.Modules.Tenancy.Tests.Domain;

/// <summary>The accent color's rules (task E2): <c>#rrggbb</c>, and WCAG contrast of 4.5:1 with white or near-black text.</summary>
public sealed class AccentColorRuleTests
{
    [Theory]
    [InlineData("#000000", "#ffffff", 21.0)]
    [InlineData("#ffffff", "#000000", 21.0)]
    [InlineData("#1d4ed8", "#1d4ed8", 1.0)]
    [InlineData("#767676", "#ffffff", 4.5422)] // WCAG's usual example: the lightest gray that passes AA on white
    [InlineData("#777777", "#ffffff", 4.4781)]
    [InlineData("#0f172a", "#ffffff", 17.8525)]
    [InlineData("#F59E0B", "#0f172a", 8.3125)]
    public void ContrastRatio_FollowsWcagRelativeLuminance(string first, string second, double expected)
    {
        Assert.Equal(expected, AccentColorRule.ContrastRatio(first, second), precision: 4);
    }

    [Theory]
    [InlineData("#1d4ed8")] // white text: 6.70
    [InlineData("#767676")] // white text: 4.54
    [InlineData("#808080")] // near-black text: 4.52
    [InlineData("#f59e0b")] // near-black text: 8.31
    [InlineData("#FFFFFF")] // near-black text: 17.85
    [InlineData("#000000")] // white text: 21
    public void HasReadableText_WhenWhiteOrNearBlackTextReaches4Point5(string color)
    {
        Assert.True(AccentColorRule.HasReadableText(color));
    }

    [Theory]
    [InlineData("#777777")] // white text: 4.48, near-black text: 3.99
    [InlineData("#7f7f7f")] // white text: 4.00, near-black text: 4.46
    [InlineData("#7a7a7a")] // white text: 4.29, near-black text: 4.16
    public void HasReadableText_IsFalse_WhenNeitherTextColorReaches4Point5(string color)
    {
        Assert.False(AccentColorRule.HasReadableText(color));
    }

    [Theory]
    [InlineData("#1d4ed8", true)]
    [InlineData("#1D4ED8", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("1d4ed8", false)]
    [InlineData("#1d4ed", false)]
    [InlineData("#1d4ed80", false)]
    [InlineData("#1g4ed8", false)]
    [InlineData("#fff", false)]
    [InlineData(" #1d4ed8", false)]
    [InlineData("#1d4ed8\n", false)]
    public void IsWellFormed_OnlyForSixHexDigitsAfterAHash(string? color, bool expected)
    {
        Assert.Equal(expected, AccentColorRule.IsWellFormed(color));
    }

    [Fact]
    public void ContrastRatio_ThrowsOnAColorThatIsNotWellFormed()
    {
        Assert.Throws<ArgumentException>(() => AccentColorRule.ContrastRatio("#fff", "#000000"));
    }
}
