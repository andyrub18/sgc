using System.Text.Json;
using System.Text.Json.Serialization;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Contracts.Events;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Tests.Contracts;

/// <summary>
/// What granting, changing and revoking a role assignment say to the audit log (task C4, ADR-0014, ADR-0022): a security action, by the administrator,
/// about the assignment under the role's and the principal's names, with the role, the principal, the scope and the dates.
/// <c>RoleAssignmentFactsTests</c> in Sgc.IntegrationTests checks the stored entries.
/// </summary>
public sealed class RoleAssignmentFactsTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 16, 15, 30, 0, TimeSpan.Zero);

    // As the audit log writes them: enums as their camelCase names.
    private static readonly JsonSerializerOptions _json = new(JsonSerializerOptions.Web)
    {
        Converters = { new StronglyTypedIdJsonConverter(), new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly RoleAssignmentId _assignment = RoleAssignmentId.From(Guid.Parse("019b2a00-0000-7000-8000-0000000000c1"));

    private static readonly RoleReference _role = new(RoleId.From(Guid.Parse("019b2a00-0000-7000-8000-0000000000a1")), "Responsable d'agence");

    private static readonly PrincipalReference _director =
        new(PrincipalType.Position, Guid.Parse("019b2a00-0000-7000-8000-0000000000b1"), "Directrice d'agence", "DIR-PV");

    private static readonly PrincipalReference _marie = new(PrincipalType.User, Guid.Parse("019b2a00-0000-7000-8000-0000000000b2"), "Marie Joseph", null);

    private static readonly OrgUnitReference _branch = new(OrgUnitId.From(Guid.Parse("019b2a00-0000-7000-8000-0000000000d1")), "PV", "Agence de Pétion-Ville");

    private readonly UserId _admin = UserId.New();

    [Fact]
    public void Granted_IsTheAdministratorGivingTheRole_ToAPosition_OnAUnitAndItsSubUnits_WithItsDates()
    {
        IAuditFact fact = new RoleAssignmentGranted(
            _assignment, new RoleAssignmentDetails(_role, _director, _branch, true, _at.AddDays(-1)), _at.AddMonths(2), _admin, _at);

        AssertFact(
            fact,
            "access.role_assignment.granted",
            "Responsable d'agence · Directrice d'agence",
            $$$"""
            {"role":{"id":"{{{_role.Id}}}","name":"Responsable d'agence"},
             "principal":{"type":"position","id":"{{{_director.Id}}}","name":"Directrice d'agence","code":"DIR-PV"},
             "unit":{"id":"{{{_branch.Id}}}","code":"PV","name":"Agence de Pétion-Ville"},
             "includeSubUnits":true,"validFrom":"2026-12-15T15:30:00+00:00","validTo":"2027-02-16T15:30:00+00:00"}
            """,
            _admin);
    }

    [Fact]
    public void Granted_AtTenantScope_ToAUser_BySgcItself_HasNoUnit_NoEnd_AndNoActor()
    {
        IAuditFact fact = new RoleAssignmentGranted(_assignment, new RoleAssignmentDetails(_role, _marie, null, false, _at), null, null, _at);

        AssertFact(
            fact,
            "access.role_assignment.granted",
            "Responsable d'agence · Marie Joseph",
            $$$"""
            {"role":{"id":"{{{_role.Id}}}","name":"Responsable d'agence"},
             "principal":{"type":"user","id":"{{{_marie.Id}}}","name":"Marie Joseph","code":null},
             "unit":null,"includeSubUnits":false,"validFrom":"2026-12-16T15:30:00+00:00","validTo":null}
            """,
            actor: null);
    }

    [Fact]
    public void Changed_IsTheAdministratorChangingTheEnd_WithTheEndBeforeAndAfter()
    {
        IAuditFact fact = new RoleAssignmentChanged(
            _assignment, new RoleAssignmentDetails(_role, _marie, _branch, false, _at.AddDays(-1)), _at.AddDays(30), null, _admin, _at);

        AssertFact(
            fact,
            "access.role_assignment.changed",
            "Responsable d'agence · Marie Joseph",
            $$$"""
            {"role":{"id":"{{{_role.Id}}}","name":"Responsable d'agence"},
             "principal":{"type":"user","id":"{{{_marie.Id}}}","name":"Marie Joseph","code":null},
             "unit":{"id":"{{{_branch.Id}}}","code":"PV","name":"Agence de Pétion-Ville"},
             "includeSubUnits":false,"validFrom":"2026-12-15T15:30:00+00:00",
             "before":{"validTo":"2027-01-15T15:30:00+00:00"},"after":{"validTo":null}}
            """,
            _admin);
    }

    [Fact]
    public void Revoked_IsTheAdministratorEndingItNow_WithTheEndBeforeAndAfter()
    {
        IAuditFact fact = new RoleAssignmentRevoked(_assignment, new RoleAssignmentDetails(_role, _marie, null, false, _at.AddDays(-1)), null, _at, _admin, _at);

        AssertFact(
            fact,
            "access.role_assignment.revoked",
            "Responsable d'agence · Marie Joseph",
            $$$"""
            {"role":{"id":"{{{_role.Id}}}","name":"Responsable d'agence"},
             "principal":{"type":"user","id":"{{{_marie.Id}}}","name":"Marie Joseph","code":null},
             "unit":null,"includeSubUnits":false,"validFrom":"2026-12-15T15:30:00+00:00",
             "before":{"validTo":null},"after":{"validTo":"2026-12-16T15:30:00+00:00"}}
            """,
            _admin);
    }

    [Fact]
    public void EachFact_HasItsOwnFactId_AUuidVersion7()
    {
        var details = new RoleAssignmentDetails(_role, _marie, null, false, _at);
        IAuditFact[] facts =
        [
            new RoleAssignmentGranted(_assignment, details, null, _admin, _at),
            new RoleAssignmentGranted(_assignment, details, null, _admin, _at),
            new RoleAssignmentChanged(_assignment, details, null, _at.AddDays(1), _admin, _at),
            new RoleAssignmentRevoked(_assignment, details, null, _at, _admin, _at),
        ];

        Assert.All(facts, fact => Assert.Equal(7, fact.FactId.Version));
        Assert.Equal(facts.Length, facts.Select(fact => fact.FactId).Distinct().Count());
    }

    private static void AssertFact(IAuditFact fact, string action, string name, string data, UserId? actor)
    {
        Assert.Equal(action, fact.Action);
        Assert.Equal(new AuditSubject("role_assignment", _assignment.Value.ToString("D"), name), fact.Subject);
        var expected = JsonDocument.Parse(data).RootElement;
        var actual = JsonSerializer.SerializeToElement(fact.Data, _json);
        Assert.True(JsonElement.DeepEquals(expected, actual), $"Expected {expected}, got {actual}.");
        Assert.Equal(actor, fact.Actor);
        Assert.Null(fact.OnBehalfOf);
        Assert.Null(fact.ConcernedTenant);
    }
}
