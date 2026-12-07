using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Tenancy;

public sealed class TenantContextTests
{
    [Fact]
    public void TenantId_WithoutATenant_Throws()
    {
        var context = new TenantContext();

        Assert.False(context.HasTenant);
        Assert.Throws<InvalidOperationException>(() => context.TenantId);
    }

    [Fact]
    public void Set_MakesTheTenantAvailable()
    {
        var context = new TenantContext();
        var tenantId = TenantId.New();

        context.Set(tenantId);

        Assert.True(context.HasTenant);
        Assert.Equal(tenantId, context.TenantId);
    }

    [Fact]
    public void Set_TheSameTenantAgain_IsAllowed()
    {
        var context = new TenantContext();
        var tenantId = TenantId.New();
        context.Set(tenantId);

        context.Set(tenantId);

        Assert.Equal(tenantId, context.TenantId);
    }

    [Fact]
    public void Set_AnotherTenant_Throws()
    {
        var context = new TenantContext();
        var first = TenantId.New();
        context.Set(first);

        Assert.Throws<InvalidOperationException>(() => context.Set(TenantId.New()));
        Assert.Equal(first, context.TenantId);
    }

    [Fact]
    public void Set_AnEmptyTenant_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TenantContext().Set(default));
    }
}
