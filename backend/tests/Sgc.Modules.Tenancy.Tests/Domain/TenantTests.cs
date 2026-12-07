using Sgc.Modules.Tenancy.Domain;

namespace Sgc.Modules.Tenancy.Tests.Domain;

public sealed class TenantTests
{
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
}
