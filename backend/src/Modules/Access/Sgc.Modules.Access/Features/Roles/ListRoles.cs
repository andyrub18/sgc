using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Access.Features.Roles;

/// <summary>
/// <c>GET /api/v1/access/roles</c>: the request's tenant's roles, by name, a page at a time, each with the permissions it gives (Phase 1 task C2).
/// </summary>
/// <remarks>
/// Keyset paging, as every list of SGC (<c>.claude/rules/backend.md</c>, Lists): sorted by name, then id, and the cursor is the last role's.
/// A role created or renamed meanwhile never shifts a page: it lands before or after the cursor.
/// </remarks>
internal static class ListRoles
{
    public const int DefaultPageSize = 50;

    public const int MaxPageSize = 100;

    private const int IdLength = 36;

    public static RouteGroupBuilder MapListRoles(this RouteGroupBuilder roles)
    {
        roles.MapGet("/", HandleAsync)
            .RequirePermission(AccessPermissions.RolesRead)
            .WithName("ListRoles")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return roles;
    }

    /// <summary>The cursor after <paramref name="role"/>: its id and its name, which no other role has together.</summary>
    public static string Cursor(RoleId role, string name) => PageCursor.Encode(role.Value.ToString("D") + name);

    /// <summary>
    /// Reads a cursor that <see cref="Cursor"/> wrote. Its name is one that a role could have, so a forged one never reaches Postgres
    /// with a NUL, which Postgres refuses in a parameter.
    /// </summary>
    public static bool TryParseCursor(string cursor, out RoleId role, out string name)
    {
        (role, name) = (default, string.Empty);
        if (!PageCursor.TryDecode(cursor, out var key)
            || key.Length is <= IdLength or > IdLength + Role.NameMaxLength
            || !Guid.TryParseExact(key.AsSpan(0, IdLength), "D", out var id)
            || id == Guid.Empty
            || Role.HasControlCharacter(key[IdLength..]))
        {
            return false;
        }

        (role, name) = (RoleId.From(id), key[IdLength..]);
        return true;
    }

    private static async Task<Ok<RolePage>> HandleAsync(
        [AsParameters] ListRolesRequest request, PermissionCatalog catalog, AccessDbContext db, CancellationToken ct)
    {
        // The validator accepted the request, so every value it holds reads.
        var pageSize = request.PageSize ?? DefaultPageSize;

        // The query filter and row-level security keep it to the request's tenant (ADR-0005).
        var roles = db.Roles.AsNoTracking();
        if (request.Cursor is { } cursor)
        {
            // A row comparison, as ORDER BY sorts: (name, id) after the cursor's, in the database's collation.
            _ = TryParseCursor(cursor, out var afterId, out var afterName);
            roles = roles.Where(role => EF.Functions.GreaterThan(ValueTuple.Create(role.Name, role.Id), ValueTuple.Create(afterName, afterId)));
        }

        // One more than the page, to know whether another page follows.
        var rows = await roles.OrderBy(role => role.Name).ThenBy(role => role.Id).Take(pageSize + 1).WithVersions().ToListAsync(ct);

        var page = rows.Take(pageSize).ToList();
        var roleCatalog = catalog.ForRoles();
        var nextCursor = rows.Count > pageSize ? Cursor(page[^1].Role.Id, page[^1].Role.Name) : null;
        return TypedResults.Ok(new RolePage([.. page.Select(row => RoleResponse.From(row.Role, row.Version, roleCatalog))], nextCursor));
    }
}

/// <summary>Which page of the tenant's roles to read.</summary>
/// <param name="PageSize">How many roles a page holds, from 1 to 100: 50 when it isn't given.</param>
/// <param name="Cursor">The previous page's <c>nextCursor</c>, to read the page after it; the first page without it. Opaque to clients.</param>
internal sealed record ListRolesRequest([FromQuery(Name = "pageSize")] int? PageSize, [FromQuery(Name = "cursor")] string? Cursor);

internal sealed class ListRolesRequestValidator : IRequestValidator<ListRolesRequest>
{
    public void Validate(ListRolesRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        errors.Range(nameof(request.PageSize), request.PageSize ?? ListRoles.DefaultPageSize, 1, ListRoles.MaxPageSize);

        // Opaque to clients, so whatever is wrong with it, it has the wrong format.
        if (request.Cursor is { } cursor && !ListRoles.TryParseCursor(cursor, out _, out _))
        {
            errors.Add(nameof(request.Cursor), ValidationCodes.Format);
        }
    }
}

/// <summary>A page of roles.</summary>
/// <param name="Items">The roles, sorted by name, then id.</param>
/// <param name="NextCursor">The cursor of the next page, or <see langword="null"/> on the last one.</param>
internal sealed record RolePage(IReadOnlyList<RoleResponse> Items, string? NextCursor);
