using System.Text.Json;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Tests.Contracts;

/// <summary>
/// What each write to the org structure says to the audit log (task B2, ADR-0014, ADR-0022): a configuration change, by the administrator,
/// about the unit under its name, with what it was before and after. The Audit module writes the data with its own serializer;
/// JSON's web defaults with the API's id converter give the same camelCase object for these values. <c>OrgUnitFactsTests</c> in
/// Sgc.IntegrationTests checks the stored entries.
/// </summary>
public sealed class OrgUnitFactsTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 12, 15, 30, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions _json = new(JsonSerializerOptions.Web) { Converters = { new StronglyTypedIdJsonConverter() } };

    private static readonly OrgUnitId _unit = OrgUnitId.From(Guid.Parse("019b1c2e-0000-7000-8000-00000000000a"));

    private static readonly OrgUnitId _parent = OrgUnitId.From(Guid.Parse("019b1c2e-0000-7000-8000-00000000000b"));

    private static readonly OrgUnitId _otherParent = OrgUnitId.From(Guid.Parse("019b1c2e-0000-7000-8000-00000000000c"));

    private readonly UserId _admin = UserId.New();

    [Fact]
    public void Created_IsTheAdministratorCreatingTheUnit_WithItsParentAndDetails()
    {
        IAuditFact fact = new OrgUnitCreated(
            _unit, new OrgUnitReference(_parent, "DG", "Direction générale"), "DRH", "Ressources humaines", "Direction", _admin, _at);

        AssertFact(
            fact,
            "organization.unit.created",
            "Ressources humaines",
            $$"""
            {"parent":{"id":"{{_parent}}","code":"DG","name":"Direction générale"},"code":"DRH","name":"Ressources humaines","type":"Direction"}
            """);
    }

    [Fact]
    public void Created_AtTheTop_HasANullParent()
    {
        IAuditFact fact = new OrgUnitCreated(_unit, null, "DG", "Direction générale", "Direction", _admin, _at);

        AssertFact(fact, "organization.unit.created", "Direction générale", """{"parent":null,"code":"DG","name":"Direction générale","type":"Direction"}""");
    }

    [Fact]
    public void Changed_IsTheAdministratorChangingTheUnit_UnderItsNewName_WithItsDetailsBeforeAndAfter()
    {
        IAuditFact fact = new OrgUnitChanged(
            _unit, new OrgUnitDetails("DRH", "Ressources humaines", "Direction"), new OrgUnitDetails("RH", "Capital humain", "Département"), _admin, _at);

        AssertFact(
            fact,
            "organization.unit.changed",
            "Capital humain",
            """
            {"before":{"code":"DRH","name":"Ressources humaines","type":"Direction"},"after":{"code":"RH","name":"Capital humain","type":"Département"}}
            """);
    }

    [Fact]
    public void Moved_IsTheAdministratorMovingTheUnit_WithItsParentBeforeAndAfter()
    {
        IAuditFact fact = new OrgUnitMoved(
            _unit, "Paie", new OrgUnitReference(_parent, "RH", "Capital humain"), new OrgUnitReference(_otherParent, "FIN", "Finances"), _admin, _at);

        AssertFact(
            fact,
            "organization.unit.moved",
            "Paie",
            $$$"""
            {"before":{"id":"{{{_parent}}}","code":"RH","name":"Capital humain"},"after":{"id":"{{{_otherParent}}}","code":"FIN","name":"Finances"}}
            """);
    }

    [Fact]
    public void Moved_ToOrFromTheTop_HasANullParentOnThatSide()
    {
        IAuditFact toTheTop = new OrgUnitMoved(_unit, "Paie", new OrgUnitReference(_parent, "RH", "Capital humain"), null, _admin, _at);
        IAuditFact fromTheTop = new OrgUnitMoved(_unit, "Paie", null, new OrgUnitReference(_parent, "RH", "Capital humain"), _admin, _at);

        AssertFact(
            toTheTop, "organization.unit.moved", "Paie", $$"""{"before":{"id":"{{_parent}}","code":"RH","name":"Capital humain"},"after":null}""");
        AssertFact(
            fromTheTop, "organization.unit.moved", "Paie", $$$"""{"before":null,"after":{"id":"{{{_parent}}}","code":"RH","name":"Capital humain"}}""");
    }

    [Fact]
    public void Archived_IsTheAdministratorArchivingTheUnit_WithTheCodeItGivesUp()
    {
        IAuditFact fact = new OrgUnitArchived(_unit, "PAIE", "Paie", _admin, _at);

        AssertFact(fact, "organization.unit.archived", "Paie", """{"code":"PAIE","name":"Paie"}""");
    }

    [Fact]
    public void HeadChanged_IsTheAdministratorChangingTheUnitsHead_WithTheHeadBeforeAndAfter()
    {
        var director = new PositionReference(PositionId.From(Guid.Parse("019b1c2e-0000-7000-8000-0000000000d1")), "DIR-PV", "Directrice d'agence");
        var deputy = new PositionReference(PositionId.From(Guid.Parse("019b1c2e-0000-7000-8000-0000000000d2")), "ADJ-PV", "Directeur adjoint");
        IAuditFact replaced = new OrgUnitHeadChanged(_unit, "Agence de Pétion-Ville", director, deputy, _admin, _at);
        IAuditFact cleared = new OrgUnitHeadChanged(_unit, "Agence de Pétion-Ville", deputy, null, _admin, _at);

        AssertFact(
            replaced,
            "organization.unit.head_changed",
            "Agence de Pétion-Ville",
            $$$"""
            {"before":{"id":"{{{director.Id}}}","code":"DIR-PV","title":"Directrice d'agence"},"after":{"id":"{{{deputy.Id}}}","code":"ADJ-PV","title":"Directeur adjoint"}}
            """);
        AssertFact(
            cleared,
            "organization.unit.head_changed",
            "Agence de Pétion-Ville",
            $$"""{"before":{"id":"{{deputy.Id}}","code":"ADJ-PV","title":"Directeur adjoint"},"after":null}""");
    }

    [Fact]
    public void EachFact_HasItsOwnFactId_AUuidVersion7()
    {
        IAuditFact[] facts =
        [
            new OrgUnitCreated(_unit, null, "DG", "Direction générale", "Direction", _admin, _at),
            new OrgUnitCreated(_unit, null, "DG", "Direction générale", "Direction", _admin, _at),
            new OrgUnitChanged(_unit, new OrgUnitDetails("A", "A", "T"), new OrgUnitDetails("B", "B", "T"), _admin, _at),
            new OrgUnitMoved(_unit, "Paie", null, null, _admin, _at),
            new OrgUnitArchived(_unit, "PAIE", "Paie", _admin, _at),
            new OrgUnitHeadChanged(_unit, "Paie", null, null, _admin, _at),
        ];

        Assert.All(facts, fact => Assert.Equal(7, fact.FactId.Version));
        Assert.Equal(facts.Length, facts.Select(fact => fact.FactId).Distinct().Count());
    }

    private void AssertFact(IAuditFact fact, string action, string name, string data)
    {
        Assert.Equal(action, fact.Action);
        Assert.Equal(new AuditSubject("org_unit", _unit.Value.ToString("D"), name), fact.Subject);
        var expected = JsonDocument.Parse(data).RootElement;
        var actual = JsonSerializer.SerializeToElement(fact.Data, _json);
        Assert.True(JsonElement.DeepEquals(expected, actual), $"Expected {expected}, got {actual}.");
        Assert.Equal(_admin, fact.Actor);
        Assert.Null(fact.OnBehalfOf);
        Assert.Null(fact.ConcernedTenant);
        Assert.Equal(_at, fact.OccurredAt);
    }
}
