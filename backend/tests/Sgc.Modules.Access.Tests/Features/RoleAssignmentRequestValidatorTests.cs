using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Features.RoleAssignments;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Access.Tests.Features;

/// <summary>
/// The codes of <c>POST /api/v1/access/role-assignments</c> and of <c>GET /api/v1/access/role-assignments</c>'s filters and paging (task C4).
/// The endpoints' 400 is in the integration tests.
/// </summary>
public sealed class RoleAssignmentRequestValidatorTests
{
    private static readonly RoleId _role = RoleId.New();

    [Fact]
    public void Create_AcceptsTenantScope_AndAUnitWithOrWithoutItsSubUnits()
    {
        Assert.Empty(ValidateCreate(Guid.CreateVersion7(), unit: null, includeSubUnits: false));
        Assert.Empty(ValidateCreate(Guid.CreateVersion7(), OrgUnitId.New(), includeSubUnits: false));
        Assert.Empty(ValidateCreate(Guid.CreateVersion7(), OrgUnitId.New(), includeSubUnits: true));
    }

    [Fact]
    public void Create_RequiresAPrincipalId_AndRefusesSubUnitsAtTenantScope()
    {
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["principalId"] = ValidationCodes.Required,
                ["includeSubUnits"] = AccessErrors.RoleAssignmentSubUnitsWithoutUnit,
            },
            ValidateCreate(Guid.Empty, unit: null, includeSubUnits: true));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("user", "019b2a00-0000-7000-8000-0000000000b1")]
    [InlineData("position", "019b2a00-0000-7000-8000-0000000000b1")]
    public void List_AcceptsNoPrincipal_OrATypeWithItsId(string? type, string? id)
    {
        Assert.Empty(ValidateList(type, id is null ? null : Guid.Parse(id)));
    }

    [Theory]
    [InlineData("User")] // JSON's camelCase names only
    [InlineData("0")]
    [InlineData("group")] // not yet
    public void List_RefusesAnotherPrincipalType(string type)
    {
        Assert.Equal(new Dictionary<string, string> { ["principalType"] = ValidationCodes.Format }, ValidateList(type, Guid.CreateVersion7()));
    }

    [Fact]
    public void List_RequiresBothHalvesOfAPrincipal()
    {
        Assert.Equal(new Dictionary<string, string> { ["principalId"] = ValidationCodes.Required }, ValidateList("user", null));
        Assert.Equal(new Dictionary<string, string> { ["principalId"] = ValidationCodes.Required }, ValidateList("user", Guid.Empty));
        Assert.Equal(new Dictionary<string, string> { ["principalType"] = ValidationCodes.Required }, ValidateList(null, Guid.CreateVersion7()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void List_RefusesAPageSizeOutOfRange(int pageSize)
    {
        Assert.Equal(new Dictionary<string, string> { ["pageSize"] = ValidationCodes.Range }, ValidateList(null, null, pageSize: pageSize));
    }

    [Theory]
    [InlineData("not-base64!")]
    [InlineData("MTIz")] // "123": no id
    public void List_RefusesACursorItDidntWrite(string cursor)
    {
        Assert.Equal(new Dictionary<string, string> { ["cursor"] = ValidationCodes.Format }, ValidateList(null, null, cursor: cursor));
    }

    [Fact]
    public void List_ReadsTheCursorItWrote()
    {
        var at = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero).AddTicks(10);
        var id = RoleAssignmentId.New();
        var cursor = ListRoleAssignments.Cursor(at, id);

        Assert.Empty(ValidateList(null, null, cursor: cursor));
        Assert.True(ListRoleAssignments.TryParseCursor(cursor, out var readAt, out var readId));
        Assert.Equal((at, id), (readAt, readId));
    }

    private static Dictionary<string, string> ValidateCreate(Guid principal, OrgUnitId? unit, bool includeSubUnits)
    {
        var errors = new ValidationErrors();
        new CreateRoleAssignmentRequestValidator().Validate(
            new CreateRoleAssignmentRequest(_role, PrincipalType.User, principal, unit, includeSubUnits), errors);
        return errors.Codes.ToDictionary();
    }

    private static Dictionary<string, string> ValidateList(string? type, Guid? id, int? pageSize = null, string? cursor = null)
    {
        var errors = new ValidationErrors();
        new ListRoleAssignmentsRequestValidator().Validate(new ListRoleAssignmentsRequest(null, type, id, null, null, pageSize, cursor), errors);
        return errors.Codes.ToDictionary();
    }
}
