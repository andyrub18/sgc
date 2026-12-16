using Sgc.Modules.Access.Domain;

namespace Sgc.Modules.Access.Tests.Domain;

/// <summary>What a template has given a tenant (task C3): the step gives a copy only what its template gained since.</summary>
public sealed class RoleTemplateGrantTests
{
    private static readonly IReadOnlyDictionary<string, RoleText> _texts = new Dictionary<string, RoleText> { ["fr"] = new("Auditeur", "Lit") };

    [Fact]
    public void Create_RecordsTheTemplatesPermissions_SortedOnce()
    {
        var grant = RoleTemplateGrant.Create(Template("audit.verify", "audit.read", "audit.verify"));

        Assert.Equal("auditor", grant.TemplateKey);
        Assert.Equal(["audit.read", "audit.verify"], grant.Permissions);
        Assert.NotEqual(Guid.Empty, grant.Id);
    }

    [Fact]
    public void NewPermissions_AreThoseTheTemplateListsAndHasntGivenYet()
    {
        var grant = RoleTemplateGrant.Create(Template("audit.read"));

        Assert.Empty(grant.NewPermissions(Template("audit.read")));
        Assert.Equal(["access.roles.read", "audit.verify"], grant.NewPermissions(Template("audit.verify", "audit.read", "access.roles.read")));
    }

    [Fact]
    public void Record_KeepsWhatItGaveBefore_SoAPermissionATemplateDropsAndListsAgainIsntGivenTwice()
    {
        var grant = RoleTemplateGrant.Create(Template("audit.read", "audit.verify"));

        grant.Record(Template("audit.read", "access.roles.read"));

        Assert.Equal(["access.roles.read", "audit.read", "audit.verify"], grant.Permissions);
        Assert.Empty(grant.NewPermissions(Template("audit.verify")));
    }

    [Fact]
    public void Record_OfAnotherTemplate_Throws()
    {
        var grant = RoleTemplateGrant.Create(Template("audit.read"));

        Assert.Throws<ArgumentException>(() => grant.Record(Template("audit.read") with { Key = "reader" }));
    }

    private static RoleTemplate Template(params string[] permissions) => new("auditor", permissions, _texts);
}
