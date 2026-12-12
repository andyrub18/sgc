using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Features.Units;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Organization.Tests.Features;

/// <summary>
/// The codes of <c>POST /api/v1/organization/units</c> and <c>PUT /api/v1/organization/units/{id}</c> (task B2), which share their rules.
/// The endpoints' 400 is in the integration tests.
/// </summary>
public sealed class UnitRequestValidatorTests
{
    [Theory]
    [InlineData("A", "N", "T")]
    [InlineData("drh-2_B", "  Ressources humaines ", "Direction\r\n")] // spaces and line breaks around a name or a type are trimmed, as OrgUnit stores them
    [InlineData("A2345678901234567890123456789012", "Direction générale", "Département")] // a 32-character code
    public void Validate_AcceptsValidDetails(string code, string name, string type)
    {
        Assert.Empty(Validate(code, name, type));
    }

    [Fact]
    public void Validate_AcceptsALongestNameAndType()
    {
        Assert.Empty(Validate("DG", new string('n', 150), new string('t', 50)));
    }

    [Fact]
    public void Validate_RequiresTheCodeTheNameAndTheType()
    {
        var required = new Dictionary<string, string>
        {
            ["code"] = ValidationCodes.Required,
            ["name"] = ValidationCodes.Required,
            ["type"] = ValidationCodes.Required,
        };

        Assert.Equal(required, Validate(null!, null!, null!));
        Assert.Equal(required, Validate("", "   ", "\t"));
    }

    [Fact]
    public void Validate_RefusesACodeOver32Characters_WithLength()
    {
        Assert.Equal(new Dictionary<string, string> { ["code"] = ValidationCodes.Length }, Validate(new string('A', 33), "N", "T"));
    }

    [Theory]
    [InlineData("D G")]
    [InlineData(" DG")] // a code isn't trimmed: the files name units by it (B7)
    [InlineData("DRH.2")]
    [InlineData("ÉCOLE")]
    [InlineData("DG\n")]
    public void Validate_RefusesACodeOtherThanAsciiLettersDigitsHyphensAndUnderscores(string code)
    {
        Assert.Equal(new Dictionary<string, string> { ["code"] = ValidationCodes.Format }, Validate(code, "N", "T"));
    }

    [Fact]
    public void Validate_RefusesANameOver150CharactersOrATypeOver50_OnceTrimmed()
    {
        Assert.Equal(
            new Dictionary<string, string> { ["name"] = ValidationCodes.Length, ["type"] = ValidationCodes.Length },
            Validate("DG", new string('n', 151), new string('t', 51)));
        Assert.Empty(Validate("DG", $" {new string('n', 150)} ", $" {new string('t', 50)} "));
    }

    [Theory]
    [InlineData("Ressources\nhumaines")]
    [InlineData("Ressources\thumaines")]
    [InlineData("Ressources\u0000humaines")]
    [InlineData("Ressources\u0085humaines")]
    public void Validate_RefusesANameOrATypeWithAControlCharacterInside(string text)
    {
        Assert.Equal(
            new Dictionary<string, string> { ["name"] = ValidationCodes.Format, ["type"] = ValidationCodes.Format },
            Validate("DG", text, text));
    }

    [Fact]
    public void Validate_ChangeUnitRequest_HasTheSameRules()
    {
        var errors = new ValidationErrors();
        new ChangeUnitRequestValidator().Validate(new ChangeUnitRequest("D G", "", new string('t', 51)), errors);

        Assert.Equal(
            new Dictionary<string, string> { ["code"] = ValidationCodes.Format, ["name"] = ValidationCodes.Required, ["type"] = ValidationCodes.Length },
            errors.Codes.ToDictionary());
    }

    [Fact]
    public void Validate_TakesAnyParent_OrNone()
    {
        // Whether the parent exists is the handler's to say, under the structure lock.
        Assert.Empty(Validate("DG", "N", "T", OrgUnitId.New()));
    }

    private static Dictionary<string, string> Validate(string code, string name, string type, OrgUnitId? parentId = null)
    {
        var errors = new ValidationErrors();
        new CreateUnitRequestValidator().Validate(new CreateUnitRequest(parentId, code, name, type), errors);
        return errors.Codes.ToDictionary();
    }
}
