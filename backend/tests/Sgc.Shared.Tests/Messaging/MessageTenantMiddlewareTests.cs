using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;
using Wolverine;

namespace Sgc.Shared.Tests.Messaging;

public sealed class MessageTenantMiddlewareTests
{
    [Fact]
    public void Before_SetsTheTenantTheMessageWasPublishedFor()
    {
        var tenant = TenantId.New();
        var tenantContext = new TenantContext();

        MessageTenantMiddleware.Before(new Envelope { TenantId = tenant.ToString() }, tenantContext);

        Assert.Equal(tenant, tenantContext.TenantId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("*DEFAULT*")] // what Wolverine writes on an envelope published without a tenant
    public void Before_LeavesAMessageWithoutATenant_WithoutOne(string? tenant)
    {
        var tenantContext = new TenantContext();

        MessageTenantMiddleware.Before(new Envelope { TenantId = tenant }, tenantContext);

        Assert.False(tenantContext.HasTenant);
    }

    [Theory]
    [InlineData("demo")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Before_RefusesATenantThatIsNotATenantId(string tenant)
    {
        var tenantContext = new TenantContext();

        Assert.Throws<InvalidMessageTenantException>(() => MessageTenantMiddleware.Before(new Envelope { TenantId = tenant }, tenantContext));
        Assert.False(tenantContext.HasTenant);
    }
}
