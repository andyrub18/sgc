using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Shared.Tests.Security;

/// <summary>Where a user holds a permission (ADR-0007; Phase 1 task C6): what it covers, as <c>ltree</c>'s <c>&lt;@</c> does in SQL.</summary>
public sealed class PermissionScopeTests
{
    [Theory]
    [InlineData("x.ab", true)]
    [InlineData("x.ab.c", true)]
    [InlineData("x.ab.c.d", true)]
    [InlineData("x.abc", false)]
    [InlineData("x", false)]
    [InlineData("y.ab", false)]
    [InlineData("x.cd", true)]
    [InlineData("x.cd.e", false)]
    [InlineData("x.c", false)]
    public void Covers_ASubtreeWithItsSubUnits_AndAUnitAlone(string path, bool covered)
    {
        // A unit lies within another when its path is the other's followed by a dot (IOrganizationQueries), not any longer text.
        var scope = PermissionScope.OnUnits(subtrees: ["x.ab"], units: ["x.cd"]);

        Assert.Equal(covered, scope.Covers(OrgUnitResource.At(path)));
    }

    [Fact]
    public void OnlyTheWholeTenant_CoversTheTopLevel()
    {
        Assert.True(PermissionScope.Tenant.Covers(OrgUnitResource.TopLevel));
        Assert.True(PermissionScope.Tenant.Covers(OrgUnitResource.At("x.ab")));
        Assert.False(PermissionScope.OnUnits(["x"], ["y"]).Covers(OrgUnitResource.TopLevel));
        Assert.False(PermissionScope.None.Covers(OrgUnitResource.TopLevel));
        Assert.False(PermissionScope.None.Covers(OrgUnitResource.At("x")));
    }

    [Fact]
    public void OnUnits_ListsEachPathOnce_InOrdinalOrder_AndLeavesOutAUnitThatASubtreeCovers()
    {
        // The lists go to SQL as they are: path <@ ANY(@subtrees) OR path = ANY(@units).
        var scope = PermissionScope.OnUnits(subtrees: ["x.cd", "x.ab", "x.cd"], units: ["z", "x.ab.e", "y", "z", "x.ab"]);

        Assert.False(scope.IsTenantWide);
        Assert.False(scope.IsNone);
        Assert.Equal(["x.ab", "x.cd"], scope.Subtrees);
        Assert.Equal(["y", "z"], scope.Units);
    }

    [Fact]
    public void OnUnits_WithoutAnyUnit_IsNone()
    {
        Assert.Same(PermissionScope.None, PermissionScope.OnUnits([], []));
        Assert.True(PermissionScope.None.IsNone);
        Assert.False(PermissionScope.Tenant.IsNone);
        Assert.Empty(PermissionScope.Tenant.Subtrees);
        Assert.Empty(PermissionScope.Tenant.Units);
    }

    [Fact]
    public void AnOrgUnitResource_NeedsAPath()
    {
        Assert.Throws<ArgumentException>(() => OrgUnitResource.At(""));
        Assert.Throws<ArgumentNullException>(() => OrgUnitResource.At(null!));
        Assert.Null(OrgUnitResource.TopLevel.Path);
        Assert.Equal(OrgUnitResource.At("x.ab"), OrgUnitResource.At("x.ab"));
    }
}
