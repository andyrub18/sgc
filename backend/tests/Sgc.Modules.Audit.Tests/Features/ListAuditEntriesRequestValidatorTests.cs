using Sgc.Modules.Audit.Features.ListEntries;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Audit.Tests.Features;

/// <summary>The codes of <c>GET /api/v1/audit/entries</c> (task F4). The endpoint's 400 is in the integration tests.</summary>
public sealed class ListAuditEntriesRequestValidatorTests
{
    [Fact]
    public void Validate_AcceptsARequestWithoutFilters()
    {
        Assert.Empty(Validate(new ListAuditEntriesRequest(null, null, null, null, null)));
    }

    [Fact]
    public void Validate_AcceptsEveryFilter()
    {
        Assert.Empty(Validate(new ListAuditEntriesRequest(
            100, "9223372036854775807", [.. Enumerable.Range(0, 20).Select(i => $"tenancy.branding.changed{i}")], "2026-12-01T00:00:00-05:00",
            "2026-12-09T15:30:00.1234567Z")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(101)]
    public void Validate_RefusesAPageSizeOutside1To100(int pageSize)
    {
        Assert.Equal(
            new Dictionary<string, string> { ["pageSize"] = ValidationCodes.Range },
            Validate(new ListAuditEntriesRequest(pageSize, null, null, null, null)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public void Validate_AcceptsAPageSizeFrom1To100(int pageSize)
    {
        Assert.Empty(Validate(new ListAuditEntriesRequest(pageSize, null, null, null, null)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("01")]
    [InlineData("-5")]
    [InlineData("+5")]
    [InlineData(" 5")]
    [InlineData("5.0")]
    [InlineData("abc")]
    [InlineData("٥")] // an Arabic-Indic digit, which a culture-aware pattern would take for 5
    [InlineData("9223372036854775808")] // beyond a long
    [InlineData("12345678901234567890")] // 20 digits
    public void Validate_RefusesACursorThatIsntASeq_AsAFormat(string cursor)
    {
        // Opaque to clients: its length is no concern of theirs.
        Assert.Equal(
            new Dictionary<string, string> { ["cursor"] = ValidationCodes.Format },
            Validate(new ListAuditEntriesRequest(null, cursor, null, null, null)));
    }

    [Fact]
    public void Validate_RefusesMoreThan20Actions()
    {
        Assert.Equal(
            new Dictionary<string, string> { ["action"] = ValidationCodes.Range },
            Validate(new ListAuditEntriesRequest(null, null, [.. Enumerable.Range(0, 21).Select(i => $"tenancy.branding.changed{i}")], null, null)));
    }

    [Fact]
    public void Validate_RefusesAnEmptyOrOversizedAction_ByItsIndex()
    {
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["action[1]"] = ValidationCodes.Required,
                ["action[2]"] = ValidationCodes.Required,
                ["action[3]"] = ValidationCodes.Length,
            },
            Validate(new ListAuditEntriesRequest(null, null, ["tenancy.branding.changed", "", "  ", new string('a', 101), new string('a', 100)], null, null)));
    }

    [Theory]
    [InlineData("2026-12-09T15:30:00Z")]
    [InlineData("2026-12-09T15:30:00.5Z")]
    [InlineData("2026-12-09T15:30:00.1234567Z")]
    [InlineData("2026-12-09T10:30:00-05:00")]
    [InlineData("2026-12-09T16:30:00.123+01:00")]
    [InlineData("2026-12-09T23:00:00+14:00")]
    public void Validate_AcceptsAnInstantWithItsOffset(string instant)
    {
        Assert.Empty(Validate(new ListAuditEntriesRequest(null, null, null, instant, null)));
        Assert.Empty(Validate(new ListAuditEntriesRequest(null, null, null, null, instant)));
    }

    [Theory]
    [InlineData("2026-12-09")] // a date alone is another instant in each time zone
    [InlineData("2026-12-09T15:30:00")] // so is a time without an offset
    [InlineData("2026-12-09T15:30Z")]
    [InlineData("2026-12-09 15:30:00Z")]
    [InlineData("2026-12-09t15:30:00z")]
    [InlineData("2026-12-09T15:30:00.12345678Z")] // finer than .NET keeps
    [InlineData("2026-12-09T15:30:00+0100")]
    [InlineData("2026-12-09T15:30:00+15:00")] // beyond the offsets that exist
    [InlineData("2026-02-30T15:30:00Z")] // a day that doesn't exist
    [InlineData("2026-12-09T24:00:00Z")]
    [InlineData("0001-01-01T00:00:00+01:00")] // before the first instant .NET holds
    [InlineData("1765294200")]
    [InlineData("Wed, 09 Dec 2026 15:30:00 GMT")]
    [InlineData("２０２６-12-09T15:30:00Z")] // fullwidth digits
    public void Validate_RefusesAnInstantNotWrittenAsIso8601WithAnOffset(string instant)
    {
        Assert.Equal(
            new Dictionary<string, string> { ["from"] = ValidationCodes.Format, ["to"] = ValidationCodes.Format },
            Validate(new ListAuditEntriesRequest(null, null, null, instant, instant)));
    }

    [Fact]
    public void Validate_RefusesAnInstantLongerThanAnyIso8601Instant_BeforeItsPattern()
    {
        var instant = "2026-12-09T15:30:00." + new string('1', 40) + "Z";
        Assert.Equal(
            new Dictionary<string, string> { ["from"] = ValidationCodes.Length, ["to"] = ValidationCodes.Length },
            Validate(new ListAuditEntriesRequest(null, null, null, instant, instant)));
    }

    [Theory]
    [InlineData("2026-12-09T15:30:00Z", "2026-12-09T15:30:00Z")] // the same instant: "to" is excluded, so nothing would match
    [InlineData("2026-12-09T15:30:00Z", "2026-12-09T10:30:00-05:00")] // the same instant in another time zone
    [InlineData("2026-12-09T15:30:00Z", "2026-12-09T16:00:00+01:00")]
    public void Validate_RefusesAToThatIsntAfterFrom(string from, string to)
    {
        Assert.Equal(
            new Dictionary<string, string> { ["to"] = ValidationCodes.Range },
            Validate(new ListAuditEntriesRequest(null, null, null, from, to)));
    }

    [Fact]
    public void Validate_ComparesFromAndToAsInstants()
    {
        // 16:30 at +02:00 is 14:30 UTC, before 15:30 UTC; read as text, it would look later.
        Assert.Equal(
            new Dictionary<string, string> { ["to"] = ValidationCodes.Range },
            Validate(new ListAuditEntriesRequest(null, null, null, "2026-12-09T15:30:00Z", "2026-12-09T16:30:00+02:00")));
        Assert.Empty(Validate(new ListAuditEntriesRequest(null, null, null, "2026-12-09T16:30:00+02:00", "2026-12-09T15:30:00Z")));
    }

    private static Dictionary<string, string> Validate(ListAuditEntriesRequest request)
    {
        var errors = new ValidationErrors();
        new ListAuditEntriesRequestValidator().Validate(request, errors);
        return errors.Codes.ToDictionary();
    }
}
