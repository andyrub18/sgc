using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Features.Positions;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Organization.Tests.Features;

/// <summary>
/// The codes of <c>POST /api/v1/organization/positions</c> and <c>PUT /api/v1/organization/positions/{id}</c> (task B3), which share their rules.
/// The endpoints' 400 is in the integration tests.
/// </summary>
public sealed class PositionRequestValidatorTests
{
    private static readonly OrgUnitId _unit = OrgUnitId.New();

    [Theory]
    [InlineData("A", "T")]
    [InlineData("cai-PV_2", "  Caissier ")] // spaces around a title are trimmed, as Position stores it
    [InlineData("A2345678901234567890123456789012", "Directrice d'agence, Pétion-Ville")] // a 32-character code
    public void Validate_AcceptsValidDetails(string code, string title)
    {
        Assert.Empty(Validate(_unit, code, title));
    }

    [Fact]
    public void Validate_AcceptsALongestTitle_AndAnyReportingLine()
    {
        Assert.Empty(Validate(_unit, "DIR", new string('t', 150), PositionId.New()));
    }

    [Fact]
    public void Validate_RequiresTheUnitTheCodeAndTheTitle()
    {
        // A body that leaves out unitId reads it as the empty id.
        var required = new Dictionary<string, string>
        {
            ["unitId"] = ValidationCodes.Required,
            ["code"] = ValidationCodes.Required,
            ["title"] = ValidationCodes.Required,
        };

        Assert.Equal(required, Validate(default, null!, null!));
        Assert.Equal(required, Validate(default, "", "  "));
    }

    [Theory]
    [InlineData("CAI PV", ValidationCodes.Format)]
    [InlineData("CAI-PV\n", ValidationCodes.Format)]
    [InlineData("CAISSIÈRE", ValidationCodes.Format)]
    [InlineData("A23456789012345678901234567890123", ValidationCodes.Length)]
    public void Validate_RefusesABadCode(string code, string expected)
    {
        Assert.Equal(new Dictionary<string, string> { ["code"] = expected }, Validate(_unit, code, "T"));
    }

    [Theory]
    [InlineData("Caissier\nprincipal", ValidationCodes.Format)]
    [InlineData("Cais\u0000sier", ValidationCodes.Format)]
    public void Validate_RefusesATitleWithAControlCharacterInside(string title, string expected)
    {
        Assert.Equal(new Dictionary<string, string> { ["title"] = expected }, Validate(_unit, "CAI", title));
    }

    [Fact]
    public void Validate_RefusesATitleOver150Characters_OnceTrimmed()
    {
        Assert.Equal(new Dictionary<string, string> { ["title"] = ValidationCodes.Length }, Validate(_unit, "CAI", new string('t', 151)));
        Assert.Empty(Validate(_unit, "CAI", $"  {new string('t', 150)}  "));
    }

    [Fact]
    public void Validate_ChangePositionRequest_HasTheSameRules()
    {
        var errors = new ValidationErrors();
        new ChangePositionRequestValidator().Validate(new ChangePositionRequest(default, "CAI PV", new string('t', 151), null), errors);

        Assert.Equal(
            new Dictionary<string, string>
            {
                ["unitId"] = ValidationCodes.Required,
                ["code"] = ValidationCodes.Format,
                ["title"] = ValidationCodes.Length,
            },
            errors.Codes.ToDictionary());
    }

    private static Dictionary<string, string> Validate(OrgUnitId unitId, string code, string title, PositionId? reportsToId = null)
    {
        var errors = new ValidationErrors();
        new CreatePositionRequestValidator().Validate(new CreatePositionRequest(unitId, code, title, reportsToId), errors);
        return errors.Codes.ToDictionary();
    }
}
