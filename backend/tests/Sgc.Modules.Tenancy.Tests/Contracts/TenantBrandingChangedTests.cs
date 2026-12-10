using System.Text.Json;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Contracts.Events;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Tenancy.Tests.Contracts;

/// <summary>
/// What a branding change says to the audit log (ADR-0014, ADR-0022): a configuration change, with its before and after.
/// The Audit module writes the data with its own serializer; JSON's web defaults give the same camelCase object for these values.
/// </summary>
public sealed class TenantBrandingChangedTests
{
    private static readonly DateTimeOffset _changedAt = new(2026, 12, 9, 15, 30, 0, TimeSpan.Zero);

    private readonly TenantId _tenant = TenantId.New();

    private readonly UserId _admin = UserId.New();

    [Fact]
    public void TheChange_IsTheAdministratorChangingTheTenant_UnderItsNewName_WithTheBrandingBeforeAndAfter()
    {
        IAuditFact fact = Changed();

        Assert.Equal("tenancy.branding.changed", fact.Action);
        Assert.Equal(new AuditSubject("tenant", _tenant.Value.ToString("D"), "Banque Acme"), fact.Subject);
        Assert.True(
            JsonElement.DeepEquals(
                JsonDocument.Parse("""
                    {"before":{"displayName":"Demo","accentColor":"#1d4ed8"},"after":{"displayName":"Banque Acme","accentColor":"#f59e0b"}}
                    """).RootElement,
                JsonSerializer.SerializeToElement(fact.Data, JsonSerializerOptions.Web)));
        Assert.Equal(_admin, fact.Actor);
        Assert.Null(fact.OnBehalfOf);
        Assert.Equal(_changedAt, fact.OccurredAt);
    }

    [Fact]
    public void TheChange_NamesTheTenantItConcerns()
    {
        // Handled in another tenant, the fact goes to the dead letters instead of that tenant's chain (ADR-0022).
        Assert.Equal(_tenant, ((IAuditFact)Changed()).ConcernedTenant);
    }

    [Fact]
    public void EachChange_HasItsOwnFactId_AUuidVersion7()
    {
        IAuditFact[] facts = [Changed(), Changed()];

        Assert.All(facts, fact => Assert.Equal(7, fact.FactId.Version));
        Assert.NotEqual(facts[0].FactId, facts[1].FactId);
    }

    private TenantBrandingChanged Changed() =>
        new(_tenant, new TenantBranding("Demo", "#1d4ed8"), new TenantBranding("Banque Acme", "#f59e0b"), _admin, _changedAt);
}
