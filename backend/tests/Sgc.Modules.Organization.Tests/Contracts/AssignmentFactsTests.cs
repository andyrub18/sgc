using System.Text.Json;
using System.Text.Json.Serialization;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Tests.Contracts;

/// <summary>
/// What starting and ending an assignment say to the audit log (task B4, ADR-0014, ADR-0022): a security action, by the administrator,
/// about the assignment under the user's name and the position's title, with the position, its unit, the user, the kind and the dates.
/// <c>AssignmentFactsTests</c> in Sgc.IntegrationTests checks the stored entries.
/// </summary>
public sealed class AssignmentFactsTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 14, 15, 30, 0, TimeSpan.Zero);

    // As the audit log writes them: enums as their camelCase names.
    private static readonly JsonSerializerOptions _json = new(JsonSerializerOptions.Web)
    {
        Converters = { new StronglyTypedIdJsonConverter(), new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly AssignmentId _assignment = AssignmentId.From(Guid.Parse("019b1c2e-0000-7000-8000-0000000000d1"));

    private static readonly AssignmentId _replacement = AssignmentId.From(Guid.Parse("019b1c2e-0000-7000-8000-0000000000d2"));

    private static readonly UserId _marie = UserId.From(Guid.Parse("019b1c2e-0000-7000-8000-0000000000e1"));

    private static readonly PositionReference _cashier =
        new(PositionId.From(Guid.Parse("019b1c2e-0000-7000-8000-0000000000a1")), "CAI-PV", "Caissier");

    private static readonly OrgUnitReference _branch = new(OrgUnitId.From(Guid.Parse("019b1c2e-0000-7000-8000-0000000000b1")), "PV", "Agence de Pétion-Ville");

    private readonly UserId _admin = UserId.New();

    [Fact]
    public void Started_IsTheAdministratorGivingThePositionToTheUser_WithItsKindAndDates()
    {
        IAuditFact fact = new AssignmentStarted(
            _assignment, _cashier, _branch, _marie, "Marie Joseph", AssignmentKind.Acting, _at.AddDays(-1), _at.AddMonths(2), _admin, _at);

        AssertFact(
            fact,
            "organization.assignment.started",
            $$$"""
            {"position":{"id":"{{{_cashier.Id}}}","code":"CAI-PV","title":"Caissier"},
             "unit":{"id":"{{{_branch.Id}}}","code":"PV","name":"Agence de Pétion-Ville"},
             "user":{"id":"{{{_marie}}}","name":"Marie Joseph"},
             "kind":"acting","startsAt":"2026-12-13T15:30:00+00:00","endsAt":"2027-02-14T15:30:00+00:00"}
            """);
    }

    [Fact]
    public void Ended_IsTheAdministratorEndingTheAssignment_WithItsEndBeforeAndAfter_AndWhatReplacedIt()
    {
        IAuditFact byHand = new AssignmentEnded(
            _assignment, _cashier, _branch, _marie, "Marie Joseph", AssignmentKind.Primary, _at.AddYears(-1), null, _at, null, _admin, _at);
        IAuditFact replaced = new AssignmentEnded(
            _assignment, _cashier, _branch, _marie, "Marie Joseph", AssignmentKind.Primary, _at.AddYears(-1), _at.AddMonths(1), _at.AddDays(7),
            _replacement, _admin, _at);

        var common = $$"""
            "position":{"id":"{{_cashier.Id}}","code":"CAI-PV","title":"Caissier"},
            "unit":{"id":"{{_branch.Id}}","code":"PV","name":"Agence de Pétion-Ville"},
            "user":{"id":"{{_marie}}","name":"Marie Joseph"},"kind":"primary","startsAt":"2025-12-14T15:30:00+00:00"
            """;
        AssertFact(
            byHand,
            "organization.assignment.ended",
            $$"""{{{common}},"before":{"endsAt":null},"after":{"endsAt":"2026-12-14T15:30:00+00:00"},"replacedBy":null}""");
        AssertFact(
            replaced,
            "organization.assignment.ended",
            $$"""
            {{{common}},"before":{"endsAt":"2027-01-14T15:30:00+00:00"},"after":{"endsAt":"2026-12-21T15:30:00+00:00"},
             "replacedBy":"{{_replacement}}"}
            """);
    }

    [Fact]
    public void EachFact_HasItsOwnFactId_AUuidVersion7()
    {
        IAuditFact[] facts =
        [
            new AssignmentStarted(_assignment, _cashier, _branch, _marie, "Marie", AssignmentKind.Primary, _at, null, _admin, _at),
            new AssignmentStarted(_assignment, _cashier, _branch, _marie, "Marie", AssignmentKind.Primary, _at, null, _admin, _at),
            new AssignmentEnded(_assignment, _cashier, _branch, _marie, "Marie", AssignmentKind.Primary, _at, null, _at, null, _admin, _at),
        ];

        Assert.All(facts, fact => Assert.Equal(7, fact.FactId.Version));
        Assert.Equal(facts.Length, facts.Select(fact => fact.FactId).Distinct().Count());
    }

    private void AssertFact(IAuditFact fact, string action, string data)
    {
        Assert.Equal(action, fact.Action);
        Assert.Equal(new AuditSubject("assignment", _assignment.Value.ToString("D"), "Marie Joseph · Caissier"), fact.Subject);
        var expected = JsonDocument.Parse(data).RootElement;
        var actual = JsonSerializer.SerializeToElement(fact.Data, _json);
        Assert.True(JsonElement.DeepEquals(expected, actual), $"Expected {expected}, got {actual}.");
        Assert.Equal(_admin, fact.Actor);
        Assert.Null(fact.OnBehalfOf);
        Assert.Null(fact.ConcernedTenant);
        Assert.Equal(_at, fact.OccurredAt);
    }
}
