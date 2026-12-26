using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.Shared.Tests.Persistence;

/// <summary>The patterns of a search on a part of a text: what the user typed is literal. The lists' integration tests run them in Postgres.</summary>
public sealed class LikePatternTests
{
    [Theory]
    [InlineData("peti", "%peti%")]
    [InlineData("100%", @"%100\%%")]
    [InlineData("a_b", @"%a\_b%")]
    [InlineData(@"a\", @"%a\\%")]
    [InlineData(@"\%", @"%\\\%%")]
    [InlineData("\uFF05\uFE6A", @"%\%\%%")]
    [InlineData("\uFF3F", @"%\_%")]
    [InlineData("\uFF3C\uFE68\u2216", @"%\\\\\\%")]
    public void Contains_EscapesTheWildcards_AndWhatUnaccentTurnsIntoOne(string text, string pattern) => Assert.Equal(pattern, LikePattern.Contains(text));

    [Theory]
    [InlineData("ana", "% ana%")]
    [InlineData("jean-p", "% jean p%")]
    [InlineData("a_b", @"% a\_b%")]
    public void StartsAWord_PutsASpaceBeforeTheText_AndForItsHyphens(string text, string pattern) => Assert.Equal(pattern, LikePattern.StartsAWord(text));
}
