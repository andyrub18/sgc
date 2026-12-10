using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Contracts.Events;
using Sgc.Modules.Tenancy.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Tenancy.Tests.Domain;

public sealed class TenantTests
{
    private static DateTimeOffset ChangedAt => new(2026, 12, 9, 15, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Create_ReturnsAnActiveTenant_WithANewId_AndTheGivenValues()
    {
        var tenant = Tenant.Create("demo", "Organisation démo", "#1d4ed8", "fr", ["fr", "ht", "en"]);
        var other = Tenant.Create("demo", "Organisation démo", "#1d4ed8", "fr", ["fr", "ht", "en"]);

        Assert.NotEqual(other.Id, tenant.Id);
        Assert.Equal("demo", tenant.Slug);
        Assert.Equal("Organisation démo", tenant.DisplayName);
        Assert.Equal("#1d4ed8", tenant.AccentColor);
        Assert.Equal("fr", tenant.DefaultLocale);
        Assert.Equal(["fr", "ht", "en"], tenant.EnabledLocales);
        Assert.Equal(TenantStatus.Active, tenant.Status);
        Assert.Empty(Events(tenant));
    }

    [Fact]
    public void Create_TrimsTheDisplayName_AndLowercasesTheAccentColor()
    {
        var tenant = Tenant.Create("demo", "  Acme  ", "#1D4ED8", "fr", ["fr"]);

        Assert.Equal("Acme", tenant.DisplayName);
        Assert.Equal("#1d4ed8", tenant.AccentColor);
    }

    [Fact]
    public void Create_KeepsItsOwnCopyOfTheEnabledLocales()
    {
        List<string> locales = ["fr", "en"];
        var tenant = Tenant.Create("demo", "Acme", "#1d4ed8", "fr", locales);

        locales.Add("ht");

        Assert.Equal(["fr", "en"], tenant.EnabledLocales);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("demo")]
    [InlineData("acme-2")]
    [InlineData("2acme")]
    [InlineData("a23456789012345678901234567890123456789012345678901234567890123")] // 63 characters
    public void Create_AcceptsASlugThatIsADnsLabel(string slug)
    {
        Assert.Equal(slug, Tenant.Create(slug, "Acme", "#1d4ed8", "fr", ["fr"]).Slug);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Demo")]
    [InlineData("-demo")]
    [InlineData("demo-")]
    [InlineData("de mo")]
    [InlineData("demo.test")]
    [InlineData("démo")]
    [InlineData("a234567890123456789012345678901234567890123456789012345678901234")] // 64 characters
    public void Create_RefusesASlugThatIsNotADnsLabel(string slug)
    {
        var error = Assert.Throws<ArgumentException>(() => Tenant.Create(slug, "Acme", "#1d4ed8", "fr", ["fr"]));

        Assert.Equal("slug", error.ParamName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")]
    [InlineData(" A ")]
    [InlineData("A2345678901234567890123456789012345678901234567890123456789012345678901234567890X")] // 81 characters
    public void Create_RefusesADisplayNameOutside2To80Characters(string displayName)
    {
        var error = Assert.Throws<ArgumentException>(() => Tenant.Create("demo", displayName, "#1d4ed8", "fr", ["fr"]));

        Assert.Equal("displayName", error.ParamName);
    }

    [Theory]
    [InlineData("Ac")]
    [InlineData("A234567890123456789012345678901234567890123456789012345678901234567890123456789X")] // 80 characters
    public void Create_AcceptsADisplayNameOf2To80Characters(string displayName)
    {
        Assert.Equal(displayName, Tenant.Create("demo", displayName, "#1d4ed8", "fr", ["fr"]).DisplayName);
    }

    [Theory]
    [InlineData("1d4ed8")]
    [InlineData("#1d4ed")]
    [InlineData("#1d4ed80")]
    [InlineData("#1g4ed8")]
    [InlineData("#fff")]
    [InlineData("blue")]
    public void Create_RefusesAnAccentColorNotWrittenAsSixHexDigits(string accentColor)
    {
        var error = Assert.Throws<ArgumentException>(() => Tenant.Create("demo", "Acme", accentColor, "fr", ["fr"]));

        Assert.Equal("accentColor", error.ParamName);
    }

    [Fact]
    public void Create_RefusesAnAccentColorWithoutReadableText()
    {
        var error = Assert.Throws<ArgumentException>(() => Tenant.Create("demo", "Acme", "#7a7a7a", "fr", ["fr"]));

        Assert.Equal("accentColor", error.ParamName);
    }

    [Fact]
    public void ChangeBranding_TrimsTheDisplayName_AndLowercasesTheAccentColor_AndKeepsTheRest()
    {
        var tenant = Tenant.Create("demo", "Organisation démo", "#1d4ed8", "fr", ["fr", "ht", "en"]);

        tenant.ChangeBranding("  Acme  ", "#F59E0B", UserId.New(), ChangedAt);

        Assert.Equal("Acme", tenant.DisplayName);
        Assert.Equal("#f59e0b", tenant.AccentColor);
        Assert.Equal("demo", tenant.Slug);
        Assert.Equal("fr", tenant.DefaultLocale);
        Assert.Equal(["fr", "ht", "en"], tenant.EnabledLocales);
        Assert.Equal(TenantStatus.Active, tenant.Status);
    }

    [Theory]
    [InlineData(" A ", "#1d4ed8", "displayName")]
    [InlineData("Ac\u0000me", "#1d4ed8", "displayName")]
    [InlineData("Banque\nAcme", "#1d4ed8", "displayName")]
    [InlineData("Acme", "#fff", "accentColor")]
    [InlineData("Acme", "#7a7a7a", "accentColor")]
    public void ChangeBranding_RefusesAValueThatCreateRefuses_AndChangesNothing(string displayName, string accentColor, string parameter)
    {
        var tenant = Tenant.Create("demo", "Organisation démo", "#1d4ed8", "fr", ["fr"]);

        var error = Assert.Throws<ArgumentException>(() => tenant.ChangeBranding(displayName, accentColor, UserId.New(), ChangedAt));

        Assert.Equal(parameter, error.ParamName);
        Assert.Equal("Organisation démo", tenant.DisplayName);
        Assert.Equal("#1d4ed8", tenant.AccentColor);
        Assert.Empty(Events(tenant));
    }

    [Fact]
    public void ChangeBranding_RaisesTenantBrandingChanged_WithTheBrandingBeforeAndAfter_WhoAndWhen()
    {
        var tenant = Tenant.Create("demo", "Organisation démo", "#1d4ed8", "fr", ["fr"]);
        var admin = UserId.New();

        tenant.ChangeBranding("  Banque Acme ", "#F59E0B", admin, ChangedAt);

        var changed = Assert.IsType<TenantBrandingChanged>(Assert.Single(Events(tenant)));
        Assert.Equal(
            new TenantBrandingChanged(
                tenant.Id, new TenantBranding("Organisation démo", "#1d4ed8"), new TenantBranding("Banque Acme", "#f59e0b"), admin, ChangedAt)
            {
                FactId = changed.FactId, // its own (ADR-0022), which TenantBrandingChangedTests checks
            },
            changed);
    }

    [Theory]
    [InlineData("Banque Acme", "#1d4ed8")] // the name only
    [InlineData("Organisation démo", "#f59e0b")] // the color only
    public void ChangeBranding_RaisesTheEvent_WhenEitherValueChanges(string displayName, string accentColor)
    {
        var tenant = Tenant.Create("demo", "Organisation démo", "#1d4ed8", "fr", ["fr"]);

        tenant.ChangeBranding(displayName, accentColor, UserId.New(), ChangedAt);

        var changed = Assert.IsType<TenantBrandingChanged>(Assert.Single(Events(tenant)));
        Assert.Equal(new TenantBranding(displayName, accentColor), changed.After);
    }

    [Theory]
    [InlineData("Organisation démo", "#1d4ed8")]
    [InlineData("  Organisation démo  ", "#1D4ED8")] // equal once trimmed and lowercased
    public void ChangeBranding_WithTheCurrentValues_ChangesNothing_AndRaisesNothing(string displayName, string accentColor)
    {
        var tenant = Tenant.Create("demo", "Organisation démo", "#1d4ed8", "fr", ["fr"]);

        tenant.ChangeBranding(displayName, accentColor, UserId.New(), ChangedAt);

        Assert.Equal("Organisation démo", tenant.DisplayName);
        Assert.Equal("#1d4ed8", tenant.AccentColor);
        Assert.Empty(Events(tenant));
    }

    [Fact]
    public void ChangeBranding_Twice_RaisesAnEventForEachChange_EachWithItsOwnBefore()
    {
        var tenant = Tenant.Create("demo", "Organisation démo", "#1d4ed8", "fr", ["fr"]);

        tenant.ChangeBranding("Banque Acme", "#1d4ed8", UserId.New(), ChangedAt);
        tenant.ChangeBranding("Banque Acme", "#f59e0b", UserId.New(), ChangedAt.AddMinutes(1));

        Assert.Equal(
            [
                (new TenantBranding("Organisation démo", "#1d4ed8"), new TenantBranding("Banque Acme", "#1d4ed8")),
                (new TenantBranding("Banque Acme", "#1d4ed8"), new TenantBranding("Banque Acme", "#f59e0b")),
            ],
            Events(tenant).Cast<TenantBrandingChanged>().Select(changed => (changed.Before, changed.After)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("fr,es")]
    [InlineData("fr,FR")]
    [InlineData("fr,fr")]
    public void Create_RefusesEnabledLocalesThatAreNotDistinctSupportedLocales(string enabledLocales)
    {
        var locales = enabledLocales.Split(',', StringSplitOptions.RemoveEmptyEntries);

        var error = Assert.Throws<ArgumentException>(() => Tenant.Create("demo", "Acme", "#1d4ed8", "fr", locales));

        Assert.Equal("enabledLocales", error.ParamName);
    }

    [Fact]
    public void Create_RefusesADefaultLocaleThatIsNotEnabled()
    {
        var error = Assert.Throws<ArgumentException>(() => Tenant.Create("demo", "Acme", "#1d4ed8", "ht", ["fr", "en"]));

        Assert.Equal("defaultLocale", error.ParamName);
    }

    private static IReadOnlyList<IIntegrationEvent> Events(Tenant tenant) => ((IHasIntegrationEvents)tenant).IntegrationEvents;
}
