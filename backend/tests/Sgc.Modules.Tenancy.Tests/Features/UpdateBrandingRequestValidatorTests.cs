using Sgc.Modules.Tenancy.Features.Branding;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Tenancy.Tests.Features;

/// <summary>The codes of <c>PUT /api/v1/tenant/branding</c> (task E2). The endpoint's 400 is in the integration tests.</summary>
public sealed class UpdateBrandingRequestValidatorTests
{
    [Theory]
    [InlineData("Ac", "#1d4ed8")]
    [InlineData("  Acme  ", "#1D4ED8")]
    [InlineData("Acme\r\n", "#1d4ed8")] // a line break around the name is trimmed, as Tenant stores it
    [InlineData("A234567890123456789012345678901234567890123456789012345678901234567890123456789X", "#f59e0b")] // 80 characters
    public void Validate_AcceptsAValidBranding(string displayName, string accentColor)
    {
        Assert.Empty(Validate(new UpdateBrandingRequest(displayName, accentColor)));
    }

    [Fact]
    public void Validate_RequiresBothValues()
    {
        Assert.Equal(
            new Dictionary<string, string> { ["displayName"] = ValidationCodes.Required, ["accentColor"] = ValidationCodes.Required },
            Validate(new UpdateBrandingRequest(null!, null!)));
        Assert.Equal(
            new Dictionary<string, string> { ["displayName"] = ValidationCodes.Required, ["accentColor"] = ValidationCodes.Required },
            Validate(new UpdateBrandingRequest("   ", "")));
    }

    [Theory]
    [InlineData("A")]
    [InlineData(" A ")] // one character once trimmed, as Tenant counts it
    [InlineData("A2345678901234567890123456789012345678901234567890123456789012345678901234567890X")] // 81 characters
    public void Validate_RefusesADisplayNameOutside2To80CharactersOnceTrimmed(string displayName)
    {
        Assert.Equal(
            new Dictionary<string, string> { ["displayName"] = ValidationCodes.Length },
            Validate(new UpdateBrandingRequest(displayName, "#1d4ed8")));
    }

    [Theory]
    [InlineData("Ac\u0000me")]
    [InlineData("Ac\tme")]
    [InlineData("Banque\nAcme")]
    [InlineData("Ac\u007fme")]
    [InlineData("Ac\u0085me")]
    public void Validate_RefusesADisplayNameWithAControlCharacter(string displayName)
    {
        Assert.Equal(
            new Dictionary<string, string> { ["displayName"] = ValidationCodes.Format },
            Validate(new UpdateBrandingRequest(displayName, "#1d4ed8")));
    }

    [Theory]
    [InlineData("1d4ed8")]
    [InlineData("#fff")]
    [InlineData("#1g4ed8")]
    [InlineData("blue")]
    public void Validate_RefusesAnAccentColorNotWrittenAsSixHexDigits(string accentColor)
    {
        Assert.Equal(
            new Dictionary<string, string> { ["accentColor"] = ValidationCodes.Format },
            Validate(new UpdateBrandingRequest("Acme", accentColor)));
    }

    [Theory]
    [InlineData("#777777")]
    [InlineData("#7f7f7f")]
    public void Validate_RefusesAnAccentColorWithoutReadableText_WithItsOwnCode(string accentColor)
    {
        Assert.Equal(
            new Dictionary<string, string> { ["accentColor"] = "tenancy.branding.accent_color_low_contrast" },
            Validate(new UpdateBrandingRequest("Acme", accentColor)));
    }

    private static Dictionary<string, string> Validate(UpdateBrandingRequest request)
    {
        var errors = new ValidationErrors();
        new UpdateBrandingRequestValidator().Validate(request, errors);
        return errors.Codes.ToDictionary();
    }
}
