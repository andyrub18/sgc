using Microsoft.Extensions.DependencyInjection;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Features.Roles;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Access.Tests.Features;

/// <summary>
/// The codes of <c>POST /api/v1/access/roles</c> and <c>PUT /api/v1/access/roles/{id}</c> (task C2), which share their rules,
/// and of <c>GET /api/v1/access/roles</c>'s paging. The endpoints' 400 is in the integration tests.
/// </summary>
public sealed class RoleRequestValidatorTests
{
    private static readonly PermissionCatalog _catalog = Catalog();

    [Theory]
    [InlineData("A", "")]
    [InlineData("  Auditeur ", " Lit les rôles\r\n")] // spaces and line breaks around them are trimmed, as Role stores them
    [InlineData("Équipe qualité", "Revoit les procédures")]
    public void Validate_AcceptsValidDetails(string name, string description)
    {
        Assert.Empty(Validate(name, description, ["access.roles.read"]));
    }

    [Fact]
    public void Validate_AcceptsALongestNameAndDescription_OnceTrimmed_AndNoPermission()
    {
        Assert.Empty(Validate($" {new string('n', 100)} ", $" {new string('d', 500)} ", []));
    }

    [Fact]
    public void Validate_RequiresTheName()
    {
        Assert.Equal(new Dictionary<string, string> { ["name"] = ValidationCodes.Required }, Validate(null!, "", []));
        Assert.Equal(new Dictionary<string, string> { ["name"] = ValidationCodes.Required }, Validate(" \t", "", []));
    }

    [Fact]
    public void Validate_RequiresTheDescriptionAndThePermissions_SentAsNull_ButTakesThemEmpty()
    {
        // A body that sends null has the member, so WithRequestValidation lets it through: null would reach the handler.
        Assert.Equal(
            new Dictionary<string, string> { ["description"] = ValidationCodes.Required, ["permissions"] = ValidationCodes.Required },
            Validate("Auditeur", null!, null!));
        Assert.Empty(Validate("Auditeur", "", []));
    }

    [Fact]
    public void Validate_RefusesANameOver100CharactersOrADescriptionOver500_OnceTrimmed()
    {
        Assert.Equal(
            new Dictionary<string, string> { ["name"] = ValidationCodes.Length, ["description"] = ValidationCodes.Length },
            Validate(new string('n', 101), new string('d', 501), []));
    }

    [Theory]
    [InlineData("Audit\neur")]
    [InlineData("Audit\teur")]
    [InlineData("Audit\u0000eur")]
    [InlineData("Audit\u0085eur")]
    public void Validate_RefusesANameOrADescriptionWithAControlCharacterInside(string text)
    {
        Assert.Equal(
            new Dictionary<string, string> { ["name"] = ValidationCodes.Format, ["description"] = ValidationCodes.Format },
            Validate(text, text, []));
    }

    [Fact]
    public void Validate_ReportsEachPermissionOutsideTheCatalog_OrThatEveryUserHolds_AtItsIndex()
    {
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["permissions[1]"] = AccessErrors.PermissionUnknown,
                ["permissions[2]"] = AccessErrors.PermissionEveryUser,
                ["permissions[3]"] = AccessErrors.PermissionUnknown, // names are compared exactly, case included
                ["permissions[4]"] = AccessErrors.PermissionUnknown,
            },
            Validate("Auditeur", "", ["access.roles.read", "documents.read", "identity.me.manage", "ACCESS.ROLES.READ", null]));
    }

    [Fact]
    public void Validate_TakesAPermissionTwice()
    {
        // Counted once, as Role stores it.
        Assert.Empty(Validate("Auditeur", "", ["access.roles.read", "access.roles.read"]));
    }

    [Fact]
    public void Validate_RefusesMoreThan500Permissions_WithLengthOnTheList()
    {
        var permissions = Enumerable.Repeat<string?>("access.roles.read", RoleRequestRules.MaxPermissions).ToList();

        Assert.Empty(Validate("Auditeur", "", permissions));
        Assert.Equal(
            new Dictionary<string, string> { ["permissions"] = ValidationCodes.Length }, Validate("Auditeur", "", [.. permissions, "documents.read"]));
    }

    [Fact]
    public void Validate_ChangeRoleRequest_HasTheSameRules_AndRequiresTheVersion()
    {
        var errors = new ValidationErrors();
        new ChangeRoleRequestValidator(_catalog).Validate(new ChangeRoleRequest("", new string('d', 501), ["identity.me.manage"], null!), errors);

        Assert.Equal(
            new Dictionary<string, string>
            {
                ["name"] = ValidationCodes.Required,
                ["description"] = ValidationCodes.Length,
                ["permissions[0]"] = AccessErrors.PermissionEveryUser,
                ["version"] = ValidationCodes.Required,
            },
            errors.Codes.ToDictionary());
    }

    // GET /roles

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(100)]
    public void ValidateList_AcceptsAPageSizeFrom1To100_OrNone(int? pageSize)
    {
        Assert.Empty(ValidateList(pageSize, null));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    [InlineData(-1)]
    public void ValidateList_RefusesAPageSizeOutside1To100(int pageSize)
    {
        Assert.Equal(new Dictionary<string, string> { ["pageSize"] = ValidationCodes.Range }, ValidateList(pageSize, null));
    }

    [Fact]
    public void ValidateList_AcceptsACursorItWrote()
    {
        var cursor = ListRoles.Cursor(RoleId.New(), "Équipe qualité");

        Assert.Empty(ValidateList(null, cursor));
        Assert.True(ListRoles.TryParseCursor(cursor, out _, out var name));
        Assert.Equal("Équipe qualité", name);
    }

    [Theory]
    [InlineData("not a cursor")]
    [InlineData("")]
    [InlineData("MDE5YjJhMDAtMDAwMC03MDAwLTgwMDAtMDAwMDAwMDAwMDBh")] // an id without a name
    [InlineData("MDAwMDAwMDAtMDAwMC0wMDAwLTAwMDAtMDAwMDAwMDAwMDAwQQ")] // the empty id
    [InlineData("eHl6QXVkaXRldXI")] // no id
    [InlineData("MDE5YjJhMDAtMDAwMC03MDAwLTgwMDAtMDAwMDAwMDAwMDBhQXVkaXQAZXVy")] // a name with a NUL
    public void ValidateList_RefusesACursorItDidntWrite_WithFormat(string cursor)
    {
        Assert.Equal(new Dictionary<string, string> { ["cursor"] = ValidationCodes.Format }, ValidateList(null, cursor));
    }

    private static Dictionary<string, string> Validate(string name, string description, IReadOnlyList<string?> permissions)
    {
        var errors = new ValidationErrors();
        new CreateRoleRequestValidator(_catalog).Validate(new CreateRoleRequest(name, description, permissions!), errors);
        return errors.Codes.ToDictionary();
    }

    private static Dictionary<string, string> ValidateList(int? pageSize, string? cursor)
    {
        var errors = new ValidationErrors();
        new ListRolesRequestValidator().Validate(new ListRolesRequest(pageSize, cursor), errors);
        return errors.Codes.ToDictionary();
    }

    // The catalog as the Host builds it, with an EveryUser permission beside the Access module's.
    private static PermissionCatalog Catalog()
    {
        var services = new ServiceCollection()
            .AddPermissions(PermissionReach.Tenant, "access.roles.read", "access.roles.manage")
            .AddPermissions(PermissionReach.EveryUser, "identity.me.manage");
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<PermissionCatalog>();
    }
}
