using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;

namespace Sgc.Modules.Organization.Tests.Domain;

/// <summary>An org unit's place in the tree, as the <c>ltree</c> column stores it (task B2, ADR-0004).</summary>
public sealed class OrgUnitPathTests
{
    private static readonly OrgUnitId _top = OrgUnitId.From(Guid.Parse("019b1c2e-0000-7000-8000-00000000000a"));

    private static readonly OrgUnitId _middle = OrgUnitId.From(Guid.Parse("019b1c2e-0000-7000-8000-00000000000b"));

    private static readonly OrgUnitId _bottom = OrgUnitId.From(Guid.Parse("019b1c2e-0000-7000-8000-00000000000c"));

    [Fact]
    public void Root_IsTheUnitsIdAs32LowercaseHexDigits()
    {
        var path = OrgUnitPath.Root(_top);

        Assert.Equal("019b1c2e00007000800000000000000a", path.Value);
        Assert.Equal(1, path.Depth);
    }

    [Fact]
    public void Child_AddsTheUnitsIdAfterADot()
    {
        var path = OrgUnitPath.Root(_top).Child(_middle).Child(_bottom);

        Assert.Equal("019b1c2e00007000800000000000000a.019b1c2e00007000800000000000000b.019b1c2e00007000800000000000000c", path.Value);
        Assert.Equal(3, path.Depth);
    }

    [Fact]
    public void IsWithin_IsTrueForThePathItself_AndForEveryPathUnderIt()
    {
        var top = OrgUnitPath.Root(_top);
        var middle = top.Child(_middle);
        var bottom = middle.Child(_bottom);

        Assert.True(top.IsWithin(top));
        Assert.True(middle.IsWithin(top));
        Assert.True(bottom.IsWithin(top));
        Assert.True(bottom.IsWithin(middle));
    }

    [Fact]
    public void IsWithin_IsFalseForAnAncestor_ASibling_AndAnotherTree()
    {
        var top = OrgUnitPath.Root(_top);
        var middle = top.Child(_middle);
        var sibling = top.Child(_bottom);

        Assert.False(top.IsWithin(middle));
        Assert.False(sibling.IsWithin(middle));
        Assert.False(middle.IsWithin(sibling));
        Assert.False(middle.IsWithin(OrgUnitPath.Root(_middle)));
    }

    [Fact]
    public void FromStored_ReadsBackWhatIsStored()
    {
        var path = OrgUnitPath.Root(_top).Child(_middle);

        Assert.Equal(path, OrgUnitPath.FromStored(path.Value));
    }

    [Theory]
    [InlineData("")]
    [InlineData("019b1c2e00007000800000000000000a.")]
    [InlineData("019b1c2e000070008000000000000000a")] // 33 digits
    [InlineData("019b1c2e00007000800000000000000")] // 31
    [InlineData("019B1C2E000070008000000000000000")] // uppercase
    [InlineData("019b1c2e-0000-7000-8000-000000000000")] // a Guid's usual form
    [InlineData("019b1c2e00007000800000000000000g")]
    [InlineData("top.middle")]
    public void FromStored_RefusesTextThatIsntAPathOfUnitIds(string stored)
    {
        Assert.Throws<ArgumentException>(() => OrgUnitPath.FromStored(stored));
    }
}
