using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Contracts.Events;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Contracts.Events;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Kernel;
using Wolverine;

namespace Sgc.IntegrationTests.Messaging;

/// <summary>
/// Every integration event survives Wolverine's serializer, as the Host configures it (ADR-0010). The first delivery hands the handler the object
/// that was published, but a delivery read back from the database (after a restart, a scheduled retry, or a dead letter replayed) is deserialized
/// from the stored envelope: an id read back empty would put a nobody in the audit log (ADR-0014).
/// </summary>
public sealed class IntegrationEventSerializationTests
{
    private static DateTimeOffset At => new(2026, 12, 9, 15, 30, 0, TimeSpan.FromHours(-5));

    /// <summary>One instance of each SGC integration event, with every value set.</summary>
    public static TheoryData<IIntegrationEvent> Events =>
    [
        new UserSignedIn(UserId.New(), At, FirstSignIn: true),
        new UserSignedOut(UserId.New(), At),
        new UserInvited(UserId.New(), "Ada Lovelace", UserId.New(), "ht", ExistingAccount: true, At),
        new UserInvitationResent(UserId.New(), "Ada Lovelace", UserId.New(), At),
        new UserDeactivated(UserId.New(), "Ada Lovelace", UserStatus.Active, UserId.New(), At),
        new UserReactivated(UserId.New(), "Ada Lovelace", UserStatus.Active, UserId.New(), At),
        new TenantBrandingChanged(
            TenantId.New(), new TenantBranding("Organisation démo", "#1d4ed8"), new TenantBranding("Banque Acme", "#f59e0b"), UserId.New(), At),
        new OrgUnitCreated(OrgUnitId.New(), new OrgUnitReference(OrgUnitId.New(), "DG", "Direction générale"), "DRH", "Ressources humaines", "Direction", UserId.New(), At),
        new OrgUnitChanged(
            OrgUnitId.New(), new OrgUnitDetails("DRH", "Ressources humaines", "Direction"), new OrgUnitDetails("RH", "Capital humain", "Département"), UserId.New(), At),
        new OrgUnitMoved(
            OrgUnitId.New(), "Paie", new OrgUnitReference(OrgUnitId.New(), "RH", "Capital humain"), new OrgUnitReference(OrgUnitId.New(), "FIN", "Finances"),
            UserId.New(), At),
        new OrgUnitArchived(OrgUnitId.New(), "PAIE", "Paie", UserId.New(), At),
        new OrgUnitHeadChanged(
            OrgUnitId.New(), "Agence de Pétion-Ville", new PositionReference(PositionId.New(), "DIR-PV", "Directrice d'agence"),
            new PositionReference(PositionId.New(), "DIR-PV-2", "Directeur d'agence"), UserId.New(), At),
        new PositionCreated(
            PositionId.New(), new OrgUnitReference(OrgUnitId.New(), "PV", "Agence de Pétion-Ville"), "CAI-PV", "Caissier",
            new PositionReference(PositionId.New(), "DIR-PV", "Directrice d'agence"), UserId.New(), At),
        new PositionChanged(
            PositionId.New(),
            new PositionDetails(new OrgUnitReference(OrgUnitId.New(), "PV", "Agence de Pétion-Ville"), "CAI-PV", "Caissier", null),
            new PositionDetails(
                new OrgUnitReference(OrgUnitId.New(), "CAP", "Agence du Cap-Haïtien"), "CAI-CAP", "Caissière principale",
                new PositionReference(PositionId.New(), "DIR-CAP", "Directeur d'agence")),
            UserId.New(),
            At),
        new PositionArchived(PositionId.New(), new OrgUnitReference(OrgUnitId.New(), "PV", "Agence de Pétion-Ville"), "CAI-PV", "Caissier", UserId.New(), At),
        new AssignmentStarted(
            AssignmentId.New(), new PositionReference(PositionId.New(), "CAI-PV", "Caissier"), new OrgUnitReference(OrgUnitId.New(), "PV", "Agence de Pétion-Ville"),
            UserId.New(), "Marie-Ange Pierre-Louis", AssignmentKind.Acting, At.AddDays(-3), At.AddMonths(2), UserId.New(), At),
        new AssignmentEnded(
            AssignmentId.New(), new PositionReference(PositionId.New(), "CAI-PV", "Caissier"), new OrgUnitReference(OrgUnitId.New(), "PV", "Agence de Pétion-Ville"),
            UserId.New(), "Marie-Ange Pierre-Louis", AssignmentKind.Primary, At.AddYears(-2), At.AddMonths(2), At, AssignmentId.New(), UserId.New(), At),
        new OrgChartImported(
            OrgChartImportId.New(), null, new ImportedFile(new string('c', 64), 7, 1, 52), new ImportedFile(new string('d', 64), 6, 0, 0), UserId.New(), At),
        new RoleCreated(RoleId.New(), new RoleDetails("Administrateur", "Toute l'organisation", ["access.roles.manage", "access.roles.read"]), "tenant_admin", null, At),
        new RoleChanged(
            RoleId.New(), new RoleDetails("Auditeur", "Lit", ["access.roles.read"]), new RoleDetails("Gestionnaire", "", ["access.roles.manage", "access.roles.read"]),
            UserId.New(), At),
        new RoleChanged(RoleId.New(), new RoleDetails("Auditeur", "Lit", ["audit.read"]), new RoleDetails("Auditeur", "Lit", ["audit.read", "audit.verify"]), null, At),
        new RoleDeleted(RoleId.New(), new RoleDetails("Auditeur", "Lit", []), null, UserId.New(), At),
        new RoleAssignmentGranted(
            RoleAssignmentId.New(),
            new RoleAssignmentDetails(
                new RoleReference(RoleId.New(), "Responsable d'agence"),
                new PrincipalReference(PrincipalType.Position, Guid.CreateVersion7(), "Directrice d'agence", "DIR-PV"),
                new OrgUnitReference(OrgUnitId.New(), "PV", "Agence de Pétion-Ville"),
                true,
                At.AddDays(-3)),
            At.AddMonths(2),
            UserId.New(),
            At),
        new RoleAssignmentGranted(
            RoleAssignmentId.New(),
            new RoleAssignmentDetails(
                new RoleReference(RoleId.New(), "Administrateur"), new PrincipalReference(PrincipalType.User, Guid.CreateVersion7(), "Marie Joseph", null), null, false, At),
            null,
            null,
            At),
        new RoleAssignmentChanged(
            RoleAssignmentId.New(),
            new RoleAssignmentDetails(
                new RoleReference(RoleId.New(), "Auditeur"), new PrincipalReference(PrincipalType.User, Guid.CreateVersion7(), "Marie Joseph", null), null, false, At),
            At.AddMonths(1),
            null,
            UserId.New(),
            At),
        new RoleAssignmentRevoked(
            RoleAssignmentId.New(),
            new RoleAssignmentDetails(
                new RoleReference(RoleId.New(), "Auditeur"), new PrincipalReference(PrincipalType.User, Guid.CreateVersion7(), "Marie Joseph", null), null, false, At),
            null,
            At,
            UserId.New(),
            At),
    ];

    [Theory]
    [MemberData(nameof(Events))]
    public void AnEvent_ReadBackFromItsEnvelope_EqualsTheOnePublished(IIntegrationEvent published)
    {
        var serializer = HostSerializer();

        var data = serializer.WriteMessage(published);
        var read = serializer.ReadFromData(published.GetType(), new Envelope { Data = data });

        Assert.Equal(published, read);
    }

    /// <summary>The cases above that the audit log records.</summary>
    public static TheoryData<IIntegrationEvent> AuditFacts => new(Events.Select(row => row.Data).Where(published => published is IAuditFact));

    [Theory]
    [MemberData(nameof(AuditFacts))]
    public void AnAuditFact_StoresItsFactId_ButNotWhatItSaysToTheAuditLog(IIntegrationEvent published)
    {
        // A redelivery read back from the database keeps its FactId, so the log appends the fact once (ADR-0022). The description is worked out
        // from the event's values, so it isn't stored: a stored copy would be one more thing that evolves by addition only.
        var fact = (IAuditFact)published;
        using var json = JsonDocument.Parse(HostSerializer().WriteMessage(published));
        var names = json.RootElement.EnumerateObject().Select(property => property.Name).ToList();

        var factId = Assert.Single(names, name => name.Equals(nameof(IAuditFact.FactId), StringComparison.OrdinalIgnoreCase));
        Assert.Equal(fact.FactId, json.RootElement.GetProperty(factId).GetGuid());
        string[] description =
        [
            nameof(IAuditFact.Action), nameof(IAuditFact.Subject), nameof(IAuditFact.Data), nameof(IAuditFact.Actor), nameof(IAuditFact.OnBehalfOf),
            nameof(IAuditFact.ConcernedTenant),
        ];
        Assert.DoesNotContain(names, name => description.Contains(name, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void AnOrgChartImported_StoredBeforeThePeopleFile_ReadsBackWithoutOne()
    {
        // Task B8 added People. An envelope that B7's code stored, still in the outbox or in the dead letters when the Host is upgraded,
        // has no such property: it reads as an import without a people file, which is what it was.
        var serializer = HostSerializer();
        var published = new OrgChartImported(OrgChartImportId.New(), new ImportedFile(new string('c', 64), 7, 1, 52), null, People: null, UserId.New(), At);
        var json = JsonNode.Parse(serializer.WriteMessage(published))!.AsObject();
        Assert.True(json.Remove(json.Single(property => property.Key.Equals(nameof(OrgChartImported.People), StringComparison.OrdinalIgnoreCase)).Key));

        var read = serializer.ReadFromData(typeof(OrgChartImported), new Envelope { Data = System.Text.Encoding.UTF8.GetBytes(json.ToJsonString()) });

        Assert.Equal(published, read);
    }

    [Fact]
    public void TheIdsAreWrittenAsUuidStrings()
    {
        var userId = UserId.New();

        var json = System.Text.Encoding.UTF8.GetString(HostSerializer().WriteMessage(new UserSignedOut(userId, At)));

        Assert.Contains($"\"{userId}\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryEventOfTheModules_HasACaseAbove()
    {
        Type[] contracts = [typeof(UserSignedIn), typeof(TenantBrandingChanged), typeof(OrgUnitCreated), typeof(RoleCreated)];
        var events = contracts
            .SelectMany(type => type.Assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IIntegrationEvent).IsAssignableFrom(type))
            .Select(type => type.Name)
            .Order();

        // An event may have several cases, such as RoleChanged with and without an actor.
        Assert.Equal(events, Events.Select(row => row.Data.GetType().Name).Distinct().Order());
    }

    // The serializer of the Host's messaging (AddMessaging), built but never started: it needs no database.
    private static Wolverine.Runtime.Serialization.IMessageSerializer HostSerializer()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(
            [new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", "Host=localhost;Database=unused")]);
        builder.Services.AddMessaging();
        using var host = builder.Build();
        return host.Services.GetRequiredService<WolverineOptions>().DefaultSerializer;
    }
}
