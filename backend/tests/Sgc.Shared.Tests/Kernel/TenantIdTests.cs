using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Kernel;

public sealed class TenantIdTests
{
    [Fact]
    public void New_CreatesATimeOrderedVersion7Guid()
    {
        Assert.Equal(7, TenantId.New().Value.Version);
    }

    [Fact]
    public void New_CreatesADifferentIdEachTime()
    {
        Assert.NotEqual(TenantId.New(), TenantId.New());
    }

    [Fact]
    public void From_KeepsTheValue_AndToStringShowsOnlyTheGuid()
    {
        var value = Guid.CreateVersion7();

        var id = TenantId.From(value);

        Assert.Equal(value, id.Value);
        Assert.Equal(value.ToString(), id.ToString());
    }

    [Fact]
    public void From_RejectsAnEmptyGuid()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TenantId.From(Guid.Empty));
    }

    [Fact]
    public void Constructor_RejectsAnEmptyGuid()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TenantId(Guid.Empty));
    }

    [Fact]
    public void Parse_ReadsTheUuidThatToStringWrites()
    {
        var id = TenantId.New();

        Assert.Equal(id, TenantId.Parse(id.ToString(), null));
        Assert.True(TenantId.TryParse(id.ToString(), null, out var parsed));
        Assert.Equal(id, parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-uuid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("0193a6e47c1d7f008000000000000001")]
    [InlineData("{0193a6e4-7c1d-7f00-8000-000000000001}")]
    [InlineData(" 0193a6e4-7c1d-7f00-8000-000000000001")]
    [InlineData("0193a6e4-7c1d-7f00-8000-000000000001 ")]
    public void TryParse_RefusesAnythingButANonEmptyUuidWithHyphens(string? text)
    {
        Assert.False(TenantId.TryParse(text, null, out var parsed));
        Assert.Equal(default, parsed);
    }

    [Fact]
    public void TryParse_ReadsUppercaseDigits_AndToStringWritesLowercase()
    {
        var id = TenantId.New();

        Assert.True(TenantId.TryParse(id.ToString().ToUpperInvariant(), null, out var parsed));
        Assert.Equal(id, parsed);
        Assert.Equal(id.ToString().ToLowerInvariant(), parsed.ToString());
    }

    [Fact]
    public void Parse_ThrowsAFormatException_NamingTheIdType()
    {
        var error = Assert.Throws<FormatException>(() => TenantId.Parse("00000000-0000-0000-0000-000000000000", null));

        Assert.Contains(nameof(TenantId), error.Message, StringComparison.Ordinal);
    }
}
