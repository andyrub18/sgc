using System.Text.RegularExpressions;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Validation;

public sealed partial class ValidationErrorsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Required_FailsOnMissingOrBlankText(string? value)
    {
        Assert.Equal(Codes(("name", ValidationCodes.Required)), new ValidationErrors().Required("Name", value).Codes);
    }

    [Fact]
    public void Required_FailsOnTheEmptyId_WhichAMissingIdPropertyLeaves()
    {
        Assert.Equal(Codes(("ownerId", ValidationCodes.Required)), new ValidationErrors().Required("OwnerId", default(TenantId)).Codes);
        Assert.Equal(Codes(("ownerId", ValidationCodes.Required)), new ValidationErrors().Required("OwnerId", (TenantId?)null).Codes);
        Assert.Equal(Codes(), new ValidationErrors().Required("OwnerId", TenantId.New()).Codes);
        Assert.Equal(Codes(), new ValidationErrors().Required("OwnerId", (TenantId?)TenantId.New()).Codes);
    }

    [Theory]
    [InlineData("a", false)]
    [InlineData("ab", true)]
    [InlineData("abcd", true)]
    [InlineData("abcde", false)]
    [InlineData(null, true)] // left to Required
    public void Length_ChecksBothBounds(string? value, bool valid)
    {
        var errors = new ValidationErrors().Length("Name", value, 2, 4);

        Assert.Equal(valid ? Codes() : Codes(("name", ValidationCodes.Length)), errors.Codes);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public void Range_ChecksBothBounds(int value, bool valid)
    {
        var errors = new ValidationErrors().Range("Priority", value, 1, 5);

        Assert.Equal(valid ? Codes() : Codes(("priority", ValidationCodes.Range)), errors.Codes);
    }

    [Fact]
    public void Range_LetsANullValuePass()
    {
        Assert.True(new ValidationErrors().Range<string>("Code", null, "a", "m").IsEmpty);
        Assert.False(new ValidationErrors().Range<string>("Code", "z", "a", "m").IsEmpty);
    }

    [Theory]
    [InlineData("#1A2B3C", true)]
    [InlineData("1A2B3C", false)]
    [InlineData(null, true)] // left to Required
    public void Matches_ChecksTheFormat(string? value, bool valid)
    {
        var errors = new ValidationErrors().Matches("AccentColor", value, HexColor());

        Assert.Equal(valid ? Codes() : Codes(("accentColor", ValidationCodes.Format)), errors.Codes);
    }

    [Fact]
    public void EachField_KeepsOnlyItsFirstError()
    {
        var errors = new ValidationErrors()
            .Required("Name", "")
            .Length("Name", "", 2, 80)
            .Add("Name", "things.name.taken");

        Assert.Equal(Codes(("name", ValidationCodes.Required)), errors.Codes);
        Assert.True(errors.Has("Name"));
        Assert.False(errors.Has("Other"));
    }

    [Fact]
    public void ARuleHelper_DoesNotCheckAFieldThatAlreadyHasAnError()
    {
        // Catastrophic backtracking on this input: if Matches ran the pattern, it would time out.
        var catastrophic = new Regex("^(a+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(1));
        var tooLong = new string('a', 40) + "!";

        var errors = new ValidationErrors().Length("Name", tooLong, 1, 20).Matches("Name", tooLong, catastrophic);

        Assert.Equal(Codes(("name", ValidationCodes.Length)), errors.Codes);
    }

    [Theory]
    [InlineData("Name too short")]
    [InlineData("tooshort")]
    [InlineData("")]
    public void Add_RefusesACodeThatIsNotAnErrorCode(string code)
    {
        Assert.Throws<ArgumentException>(() => new ValidationErrors().Add("Name", code));
    }

    [Theory]
    [InlineData("DisplayName", "displayName")]
    [InlineData("displayName", "displayName")]
    [InlineData("Owner.Name", "owner.name")]
    [InlineData("Items[0].Name", "items[0].name")]
    public void FieldNames_AreCamelCasedLikeTheJson(string field, string jsonPath)
    {
        Assert.Equal(Codes((jsonPath, "things.field.invalid")), new ValidationErrors().Add(field, "things.field.invalid").Codes);
    }

    [Fact]
    public void ANewCollector_IsEmpty()
    {
        Assert.True(new ValidationErrors().IsEmpty);
        Assert.False(new ValidationErrors().Add("Name", ValidationCodes.Required).IsEmpty);
    }

    private static Dictionary<string, string> Codes(params (string Field, string Code)[] codes) =>
        codes.ToDictionary(code => code.Field, code => code.Code);

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();
}
