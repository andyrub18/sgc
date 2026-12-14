using System.Text.Json;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Tests.Contracts;

/// <summary>
/// What each write to a position says to the audit log (task B3, ADR-0014, ADR-0022): a configuration change, by the administrator,
/// about the position under its title, with its unit and reporting line. <c>PositionFactsTests</c> in Sgc.IntegrationTests checks the stored entries.
/// </summary>
public sealed class PositionFactsTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 14, 15, 30, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions _json = new(JsonSerializerOptions.Web) { Converters = { new StronglyTypedIdJsonConverter() } };

    private static readonly PositionId _position = PositionId.From(Guid.Parse("019b1c2e-0000-7000-8000-0000000000a1"));

    private static readonly OrgUnitReference _branch = new(OrgUnitId.From(Guid.Parse("019b1c2e-0000-7000-8000-0000000000b1")), "PV", "Agence de Pétion-Ville");

    private static readonly OrgUnitReference _otherBranch =
        new(OrgUnitId.From(Guid.Parse("019b1c2e-0000-7000-8000-0000000000b2")), "CAP", "Agence du Cap-Haïtien");

    private static readonly PositionReference _director =
        new(PositionId.From(Guid.Parse("019b1c2e-0000-7000-8000-0000000000c1")), "DIR-PV", "Directrice d'agence");

    private readonly UserId _admin = UserId.New();

    [Fact]
    public void Created_IsTheAdministratorCreatingThePosition_WithItsUnitAndReportingLine()
    {
        IAuditFact fact = new PositionCreated(_position, _branch, "CAI-PV", "Caissier", _director, _admin, _at);

        AssertFact(
            fact,
            "organization.position.created",
            "Caissier",
            $$$"""
            {"unit":{"id":"{{{_branch.Id}}}","code":"PV","name":"Agence de Pétion-Ville"},"code":"CAI-PV","title":"Caissier",
             "reportsTo":{"id":"{{{_director.Id}}}","code":"DIR-PV","title":"Directrice d'agence"}}
            """);
    }

    [Fact]
    public void Created_ReportingToNoOne_HasANullReportingLine()
    {
        IAuditFact fact = new PositionCreated(_position, _branch, "DIR-PV", "Directrice d'agence", null, _admin, _at);

        AssertFact(
            fact,
            "organization.position.created",
            "Directrice d'agence",
            $$"""{"unit":{"id":"{{_branch.Id}}","code":"PV","name":"Agence de Pétion-Ville"},"code":"DIR-PV","title":"Directrice d'agence","reportsTo":null}""");
    }

    [Fact]
    public void Changed_IsTheAdministratorChangingThePosition_UnderItsNewTitle_WithItsDetailsBeforeAndAfter()
    {
        IAuditFact fact = new PositionChanged(
            _position,
            new PositionDetails(_branch, "CAI-PV", "Caissier", _director),
            new PositionDetails(_otherBranch, "CAI-CAP", "Caissière principale", null),
            _admin,
            _at);

        AssertFact(
            fact,
            "organization.position.changed",
            "Caissière principale",
            $$$"""
            {"before":{"unit":{"id":"{{{_branch.Id}}}","code":"PV","name":"Agence de Pétion-Ville"},"code":"CAI-PV","title":"Caissier",
                       "reportsTo":{"id":"{{{_director.Id}}}","code":"DIR-PV","title":"Directrice d'agence"}},
             "after":{"unit":{"id":"{{{_otherBranch.Id}}}","code":"CAP","name":"Agence du Cap-Haïtien"},"code":"CAI-CAP","title":"Caissière principale",
                      "reportsTo":null}}
            """);
    }

    [Fact]
    public void Archived_IsTheAdministratorArchivingThePosition_WithItsUnitAndTheCodeItGivesUp()
    {
        IAuditFact fact = new PositionArchived(_position, _branch, "CAI-PV", "Caissier", _admin, _at);

        AssertFact(
            fact,
            "organization.position.archived",
            "Caissier",
            $$"""{"unit":{"id":"{{_branch.Id}}","code":"PV","name":"Agence de Pétion-Ville"},"code":"CAI-PV","title":"Caissier"}""");
    }

    [Fact]
    public void EachFact_HasItsOwnFactId_AUuidVersion7()
    {
        IAuditFact[] facts =
        [
            new PositionCreated(_position, _branch, "CAI-PV", "Caissier", null, _admin, _at),
            new PositionCreated(_position, _branch, "CAI-PV", "Caissier", null, _admin, _at),
            new PositionChanged(
                _position, new PositionDetails(_branch, "A", "A", null), new PositionDetails(_branch, "B", "B", null), _admin, _at),
            new PositionArchived(_position, _branch, "CAI-PV", "Caissier", _admin, _at),
        ];

        Assert.All(facts, fact => Assert.Equal(7, fact.FactId.Version));
        Assert.Equal(facts.Length, facts.Select(fact => fact.FactId).Distinct().Count());
    }

    private void AssertFact(IAuditFact fact, string action, string title, string data)
    {
        Assert.Equal(action, fact.Action);
        Assert.Equal(new AuditSubject("position", _position.Value.ToString("D"), title), fact.Subject);
        var expected = JsonDocument.Parse(data).RootElement;
        var actual = JsonSerializer.SerializeToElement(fact.Data, _json);
        Assert.True(JsonElement.DeepEquals(expected, actual), $"Expected {expected}, got {actual}.");
        Assert.Equal(_admin, fact.Actor);
        Assert.Null(fact.OnBehalfOf);
        Assert.Null(fact.ConcernedTenant);
        Assert.Equal(_at, fact.OccurredAt);
    }
}
