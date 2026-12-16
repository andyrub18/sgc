using System.Text.Json;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Contracts.Events;
using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Tests.Contracts;

/// <summary>
/// What each write to a role says to the audit log (task C2, ADR-0014, ADR-0022): a configuration change, by the administrator, about the role
/// under its name, with its permissions, and before and after a change. <c>RoleFactsTests</c> in Sgc.IntegrationTests checks the stored entries.
/// </summary>
public sealed class RoleFactsTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 15, 15, 30, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions _json = new(JsonSerializerOptions.Web) { Converters = { new StronglyTypedIdJsonConverter() } };

    private static readonly RoleId _role = RoleId.From(Guid.Parse("019b2a00-0000-7000-8000-00000000000a"));

    private readonly UserId _admin = UserId.New();

    [Fact]
    public void Created_IsTheAdministratorCreatingTheRole_WithItsDetailsAndNoTemplate()
    {
        IAuditFact fact = new RoleCreated(_role, new RoleDetails("Auditeur", "Lit les rôles", ["access.roles.read"]), null, _admin, _at);

        AssertFact(
            fact,
            "access.role.created",
            "Auditeur",
            """{"name":"Auditeur","description":"Lit les rôles","permissions":["access.roles.read"],"templateKey":null}""",
            _admin);
    }

    [Fact]
    public void Created_BySgcItself_HasNoActor_AndTenantAdminsCarriesItsKeyAndTheCatalog()
    {
        IAuditFact fact = new RoleCreated(
            _role, new RoleDetails("Administrateur", "", ["access.roles.manage", "access.roles.read"]), "tenant_admin", null, _at);

        AssertFact(
            fact,
            "access.role.created",
            "Administrateur",
            """{"name":"Administrateur","description":"","permissions":["access.roles.manage","access.roles.read"],"templateKey":"tenant_admin"}""",
            actor: null);
    }

    [Fact]
    public void Changed_IsTheAdministratorChangingTheRole_UnderItsNewName_WithItsPermissionsBeforeAndAfter()
    {
        IAuditFact fact = new RoleChanged(
            _role,
            new RoleDetails("Auditeur", "Lit", ["access.roles.read"]),
            new RoleDetails("Gestionnaire", "Gère", ["access.roles.manage", "access.roles.read"]),
            _admin,
            _at);

        AssertFact(
            fact,
            "access.role.changed",
            "Gestionnaire",
            """
            {"before":{"name":"Auditeur","description":"Lit","permissions":["access.roles.read"]},"after":{"name":"Gestionnaire","description":"Gère","permissions":["access.roles.manage","access.roles.read"]}}
            """,
            _admin);
    }

    [Fact]
    public void Changed_BySgcItself_HasNoActor()
    {
        // A template's copy getting the permissions its template gained (C3).
        IAuditFact fact = new RoleChanged(
            _role, new RoleDetails("Auditeur", "Lit", ["audit.read"]), new RoleDetails("Auditeur", "Lit", ["audit.read", "audit.verify"]), null, _at);

        AssertFact(
            fact,
            "access.role.changed",
            "Auditeur",
            """
            {"before":{"name":"Auditeur","description":"Lit","permissions":["audit.read"]},"after":{"name":"Auditeur","description":"Lit","permissions":["audit.read","audit.verify"]}}
            """,
            actor: null);
    }

    [Fact]
    public void Deleted_IsTheAdministratorDeletingTheRole_WithItsLastDetails()
    {
        IAuditFact fact = new RoleDeleted(_role, new RoleDetails("Auditeur", "Lit", []), null, _admin, _at);

        AssertFact(fact, "access.role.deleted", "Auditeur", """{"name":"Auditeur","description":"Lit","permissions":[],"templateKey":null}""", _admin);
    }

    [Fact]
    public void EachFact_HasItsOwnFactId_AUuidVersion7()
    {
        var details = new RoleDetails("A", "", []);
        IAuditFact[] facts =
        [
            new RoleCreated(_role, details, null, _admin, _at),
            new RoleCreated(_role, details, null, _admin, _at),
            new RoleChanged(_role, details, details with { Name = "B" }, _admin, _at),
            new RoleDeleted(_role, details, null, _admin, _at),
        ];

        Assert.All(facts, fact => Assert.Equal(7, fact.FactId.Version));
        Assert.Equal(facts.Length, facts.Select(fact => fact.FactId).Distinct().Count());
    }

    [Fact]
    public void RoleDetails_AreEqual_WhenTheirPermissionsAreTheSameInTheSameOrder()
    {
        // A record compares a list by reference: RoleDetails compares its items, which the domain's no-change check and the serialization test need.
        Assert.Equal(new RoleDetails("A", "d", ["x.y", "x.z"]), new RoleDetails("A", "d", new List<string> { "x.y", "x.z" }));
        Assert.Equal(new RoleDetails("A", "d", ["x.y"]).GetHashCode(), new RoleDetails("A", "d", new List<string> { "x.y" }).GetHashCode());
        Assert.NotEqual(new RoleDetails("A", "d", ["x.y", "x.z"]), new RoleDetails("A", "d", ["x.z", "x.y"]));
        Assert.NotEqual(new RoleDetails("A", "d", ["x.y"]), new RoleDetails("a", "d", ["x.y"]));
        Assert.NotEqual(new RoleDetails("A", "d", ["x.y"]), new RoleDetails("A", "D", ["x.y"]));
    }

    [Fact]
    public void RoleDetails_HasTheThreeMembersItsEqualityCompares()
    {
        // A member added to RoleDetails needs its place in Equals and GetHashCode, or the serialization test can't see it fail to round-trip.
        Assert.Equal(
            ["Description", "Name", "Permissions"],
            typeof(RoleDetails).GetProperties().Where(property => property.Name != "EqualityContract").Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    private static void AssertFact(IAuditFact fact, string action, string name, string data, UserId? actor)
    {
        Assert.Equal(action, fact.Action);
        Assert.Equal(new AuditSubject("role", _role.Value.ToString("D"), name), fact.Subject);
        var expected = JsonDocument.Parse(data).RootElement;
        var actual = JsonSerializer.SerializeToElement(fact.Data, _json);
        Assert.True(JsonElement.DeepEquals(expected, actual), $"Expected {expected}, got {actual}.");
        Assert.Equal(actor, fact.Actor);
        Assert.Null(fact.OnBehalfOf);
        Assert.Null(fact.ConcernedTenant);
        Assert.Equal(_at, fact.OccurredAt);
    }
}
