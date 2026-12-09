using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Domain;
using Sgc.Modules.Tenancy.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Tenancy.Features.Branding;

/// <summary>
/// <c>PUT /api/v1/tenant/branding</c>: an administrator changes the name and the accent color that the UI shows for the request's tenant.
/// A change publishes <c>TenantBrandingChanged</c> (task E3), which the audit log records.
/// </summary>
internal static class UpdateBranding
{
    public static RouteGroupBuilder MapUpdateBranding(this RouteGroupBuilder tenant)
    {
        // PHASE-1: require the permission at Tenant scope (Access module). RequirePermission accepts it in any scope (ADR-0007),
        // and the branding is tenant-wide: a role assigned on one org unit mustn't change it.
        tenant.MapPut("/branding", HandleAsync)
            .RequirePermission(TenancyPermissions.BrandingManage)
            .WithName("UpdateTenantBranding")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return tenant;
    }

    private static async Task<Results<Ok<BrandingResponse>, ProblemHttpResult>> HandleAsync(
        UpdateBrandingRequest request,
        ClaimsPrincipal user,
        ITenantContext tenantContext,
        IIdentityQueries identity,
        TimeProvider clock,
        TenancyDbContext db,
        CancellationToken ct)
    {
        // RequirePermission let only a session through, and every session has SGC's user id (D3).
        var userId = identity.FindUserId(user) ?? throw new InvalidOperationException("The session has no SGC user id.");

        // tenancy.tenants is global, with no query filter or row-level security, and sgc_app may update any row:
        // the request's tenant is the only thing that picks the row, never an id from the request (ADR-0005).
        var tenantId = tenantContext.TenantId;
        var tenant = await db.Tenants.SingleAsync(candidate => candidate.Id == tenantId, ct);

        // Saving publishes TenantBrandingChanged through the outbox, in the same transaction (ADR-0010), and in the request's tenant:
        // the tenant the event is about.
        tenant.ChangeBranding(request.DisplayName, request.AccentColor, userId, clock.GetUtcNow());
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return TenancyErrors.BrandingChangedConcurrently.ToProblem();
        }

        return TypedResults.Ok(BrandingResponse.From(tenant));
    }
}

/// <summary>The new branding. Both values are required: the request replaces the branding.</summary>
/// <param name="DisplayName">
/// The organization's name: 2 to 80 characters once the spaces around it are removed, with no control character (tab, line break…). It's stored trimmed.
/// </param>
/// <param name="AccentColor">
/// The UI's accent color, <c>#rrggbb</c> in either case, stored lowercase. White or near-black (<c>#0f172a</c>) text on it must reach
/// a WCAG contrast of 4.5:1.
/// </param>
/// <remarks>
/// The JSON reader leaves a property that the body omits, or sends as <see langword="null"/>, at <see langword="null"/>:
/// the validator answers <c>validation.required</c> for it.
/// </remarks>
internal sealed record UpdateBrandingRequest(string DisplayName, string AccentColor);

internal sealed class UpdateBrandingRequestValidator : IRequestValidator<UpdateBrandingRequest>
{
    public void Validate(UpdateBrandingRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        // The name is checked trimmed, as Tenant checks and stores it: " A " would pass here and throw there.
        var displayName = request.DisplayName?.Trim();
        errors
            .Required(nameof(request.DisplayName), request.DisplayName)
            .Length(nameof(request.DisplayName), displayName, Tenant.DisplayNameMinLength, Tenant.DisplayNameMaxLength);
        if (displayName is not null && Tenant.HasControlCharacter(displayName))
        {
            errors.Add(nameof(request.DisplayName), ValidationCodes.Format);
        }

        // A field keeps its first error, so a missing color stays validation.required.
        errors.Required(nameof(request.AccentColor), request.AccentColor);
        if (!AccentColorRule.IsWellFormed(request.AccentColor))
        {
            errors.Add(nameof(request.AccentColor), ValidationCodes.Format);
        }
        else if (!AccentColorRule.HasReadableText(request.AccentColor))
        {
            errors.Add(nameof(request.AccentColor), TenancyErrors.AccentColorLowContrast);
        }
    }
}
