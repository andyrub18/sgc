using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Contracts.Events;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Kernel;
using Wolverine;

namespace Sgc.IntegrationTests.Messaging;

/// <summary>
/// Every integration event survives Wolverine's serializer, as the Host configures it (ADR-0010). The first delivery hands the handler the object
/// that was published, but a delivery read back from the database (after a restart, a scheduled retry, or a dead letter replayed) is deserialized
/// from the stored envelope: an id read back empty would put a nobody in the audit log (ADR-0014).
/// </summary>
public sealed class IntegrationEventSerializationTests
{
    private static DateTimeOffset At => new(2026, 12, 9, 15, 30, 0, TimeSpan.FromHours(-5));

    /// <summary>One instance of each SGC integration event, with every value set.</summary>
    public static TheoryData<IIntegrationEvent> Events =>
    [
        new UserSignedIn(UserId.New(), At, FirstSignIn: true),
        new UserSignedOut(UserId.New(), At),
        new TenantBrandingChanged(
            TenantId.New(), new TenantBranding("Organisation démo", "#1d4ed8"), new TenantBranding("Banque Acme", "#f59e0b"), UserId.New(), At),
    ];

    [Theory]
    [MemberData(nameof(Events))]
    public void AnEvent_ReadBackFromItsEnvelope_EqualsTheOnePublished(IIntegrationEvent published)
    {
        var serializer = HostSerializer();

        var data = serializer.WriteMessage(published);
        var read = serializer.ReadFromData(published.GetType(), new Envelope { Data = data });

        Assert.Equal(published, read);
    }

    [Fact]
    public void TheIdsAreWrittenAsUuidStrings()
    {
        var userId = UserId.New();

        var json = System.Text.Encoding.UTF8.GetString(HostSerializer().WriteMessage(new UserSignedOut(userId, At)));

        Assert.Contains($"\"{userId}\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryEventOfTheModules_HasACaseAbove()
    {
        Type[] contracts = [typeof(UserSignedIn), typeof(TenantBrandingChanged)];
        var events = contracts
            .SelectMany(type => type.Assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IIntegrationEvent).IsAssignableFrom(type))
            .Select(type => type.Name)
            .Order();

        Assert.Equal(events, Events.Select(row => row.Data.GetType().Name).Order());
    }

    // The serializer of the Host's messaging (AddMessaging), built but never started: it needs no database.
    private static Wolverine.Runtime.Serialization.IMessageSerializer HostSerializer()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(
            [new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", "Host=localhost;Database=unused")]);
        builder.Services.AddMessaging();
        using var host = builder.Build();
        return host.Services.GetRequiredService<WolverineOptions>().DefaultSerializer;
    }
}
