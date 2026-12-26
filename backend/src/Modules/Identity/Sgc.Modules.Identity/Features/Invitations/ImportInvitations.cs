using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Modules.Tenancy.Contracts.Queries;
using Sgc.Shared.Infrastructure.Csv;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Identity.Features.Invitations;

/// <summary>
/// <c>POST /api/v1/users/invitations/import</c>: invites the people of the org chart import's people file (Phase 1 task D7), each as an invitation
/// by hand does (<see cref="UserInvitations"/>), and reports how many are left and each error with its line and column.
/// </summary>
/// <remarks>
/// <para>
/// A dry run, the default, invites nobody. A commit of a file with an error invites nobody either.
/// </para>
/// <para>
/// A commit invites at most <see cref="MaxPeople"/> people, in the file's order, and says how many are left: the client sends the file again while some are
/// and the last commit invited someone (owner's decision, 2026-12-26). Each person takes a call to the identity provider, so a whole file could outlast
/// a proxy's timeout, and the count shows the progress. A slow provider ends the commit sooner (<see cref="MaxDuration"/>). Each invitation is saved on its own: whatever stops a commit halfway, those saved stay, and the next one
/// skips them, since they're users by then. Nobody gets a second email.
/// </para>
/// <para>
/// When the identity provider is unavailable, the commit stops there. When it refuses one person, that line gets the error and the commit goes on:
/// they don't count among the <see cref="MaxPeople"/>, so those refused at the top of a file never keep the others from being invited.
/// </para>
/// </remarks>
internal static class ImportInvitations
{
    /// <summary>The most people a commit invites.</summary>
    public const int MaxPeople = 100;

    /// <summary>
    /// How long a commit goes on inviting: with the last person's call, which may take 10 seconds, it answers within a proxy's usual minute.
    /// </summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromSeconds(30);

    /// <summary>A request's most bytes: the file at its largest, and the form's other parts.</summary>
    public const int MaxRequestLength = 3 * 1024 * 1024;

    public static RouteGroupBuilder MapImportInvitations(this RouteGroupBuilder users)
    {
        users.MapPost("/invitations/import", HandleAsync)
            .RequirePermission(IdentityPermissions.ManageUsers)
            .WithName("ImportInvitations")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .TakesFiles(MaxRequestLength);

        return users;
    }

    private static async Task<Ok<InvitationImportReport>> HandleAsync(
        [AsParameters] ImportInvitationsRequest request,
        ClaimsPrincipal principal,
        IIdentityQueries users,
        ITenancyQueries tenancy,
        UserInvitations invitations,
        IdentityDbContext db,
        TimeProvider clock,
        CancellationToken ct)
    {
        var startedAt = clock.GetTimestamp();

        // RequirePermission let only a session through, and every session has SGC's user id (D3).
        var invitedBy = principal.FindUserId() ?? throw new InvalidOperationException("The session has no SGC user id.");

        // The validator requires the file.
        var read = CsvReader.Read(await CsvUpload.ReadAsync(request.People!, ct), PeopleFile.Columns.ToArray(), CsvUpload.MaxRows);
        if (read.Errors.Count > 0)
        {
            // As the org chart's import: a file that doesn't read as CSV, or lacks a column, isn't checked further.
            return TypedResults.Ok(new InvitationImportReport(0, 0, 0, [.. read.Errors.Select(error => new InvitationImportError(error.Line, error.Column, error.Code))]));
        }

        // The query filter reads the request's tenant only (ADR-0005): another tenant's user is someone to invite.
        var found = await users.FindUsersByEmailAsync(PeopleFile.Addresses(read.Rows), ct);
        var file = PeopleFile.Read(read.Rows, found.ContainsKey, await tenancy.GetLocalesAsync(ct));
        if (request.DryRun != false || file.Errors.Count > 0)
        {
            return TypedResults.Ok(new InvitationImportReport(file.ToInvite.Count, file.AlreadyUsers, 0, file.Errors));
        }

        var (invited, alreadyUsers) = (0, file.AlreadyUsers);
        var errors = new List<InvitationImportError>();
        foreach (var person in file.ToInvite)
        {
            if (invited == MaxPeople || clock.GetElapsedTime(startedAt) >= MaxDuration)
            {
                break;
            }

            var result = await invitations.InviteAsync(person.Invitation, invitedBy, ct);
            if (result.IsSuccess)
            {
                invited++;
            }
            else if (result.Error == IdentityErrors.IdentityProviderUnavailable)
            {
                // Not this person's error: every other call would likely fail too, after up to 10 seconds each.
                errors.Add(new InvitationImportError(null, null, result.Error.Code));
                break;
            }
            else if (result.Error == IdentityErrors.UserEmailTaken && await db.IsEmailTakenAsync(person.Invitation.Email, ct))
            {
                // Another request invited them since this one read the users, such as the same file sent twice.
                alreadyUsers++;
            }
            else
            {
                errors.Add(new InvitationImportError(person.Line, null, result.Error!.Code));
            }
        }

        return TypedResults.Ok(new InvitationImportReport(file.ToInvite.Count - invited - (alreadyUsers - file.AlreadyUsers), alreadyUsers, invited, errors));
    }
}

/// <summary>The people file, and whether to invite.</summary>
/// <param name="People">
/// The people file: CSV, UTF-8, with the columns <c>email</c>, <c>first_name</c>, <c>last_name</c> and <c>language</c>. Its other columns are
/// the org chart import's, and ignored here. At most 2 MiB and 5,000 rows. Required.
/// </param>
/// <param name="DryRun">Whether to report only, without inviting: <see langword="true"/> unless the form says <c>false</c>.</param>
internal sealed record ImportInvitationsRequest([FromForm(Name = "people")] IFormFile? People, [FromForm(Name = "dryRun")] bool? DryRun);

internal sealed class ImportInvitationsRequestValidator : IRequestValidator<ImportInvitationsRequest>
{
    public void Validate(ImportInvitationsRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        if (request.People is null)
        {
            errors.Add(nameof(request.People), ValidationCodes.Required);
        }
        else if (request.People.Length > CsvUpload.MaxFileLength)
        {
            errors.Add(nameof(request.People), IdentityErrors.InvitationFileTooLarge);
        }
    }
}

/// <summary>What the request did, and what is left to do. A person on several lines counts once.</summary>
/// <param name="ToInvite">
/// The people still to invite once this request is done: all of them after a dry run, or a commit whose file has errors. After any other commit,
/// send the file again while this isn't 0 and <paramref name="Invited"/> isn't either: a commit that invites nobody met only people it can't invite,
/// or the identity provider's outage, which <paramref name="Errors"/> says. A person with an error in the file doesn't count here; one the commit
/// couldn't invite does.
/// </param>
/// <param name="AlreadyUsers">The people who are users of the tenant already, whatever their status: they get no invitation.</param>
/// <param name="Invited">The people this request invited, at most 100: 0 in a dry run.</param>
/// <param name="Errors">
/// The errors, by line and column. A file that doesn't read as CSV, or lacks a column, gets only those errors, and the counts are 0.
/// A commit also gives those of the invitations: the identity provider unavailable, without a line, or what an invitation by hand would answer,
/// on the person's first line, such as the provider's refusal.
/// </param>
internal sealed record InvitationImportReport(int ToInvite, int AlreadyUsers, int Invited, IReadOnlyList<InvitationImportError> Errors);
