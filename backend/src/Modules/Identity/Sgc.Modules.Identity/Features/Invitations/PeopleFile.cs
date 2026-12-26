using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Shared.Infrastructure.Csv;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.Invitations;

/// <summary>
/// The people file as the invitations read it (Phase 1 task D7): whom to invite, who is a user already, and each error with its line and column.
/// The org chart's import reads the same file for the positions (B8).
/// </summary>
/// <remarks>
/// <para>
/// A person is an address, whatever the case of its ASCII letters, and may be on several lines, one per position. Their first line gives the invitation's
/// names and language, under the rules of an invitation made by hand (<see cref="InviteUserRequestValidator"/>). A later line gives the same ones
/// or leaves them empty (owner's decision, 2026-12-26). An empty language is the tenant's default, as in an invitation by hand.
/// </para>
/// <para>
/// A line whose address a user of the tenant has, whatever their status, invites nobody, and its names and language aren't read:
/// so the same file can be sent again after a failure, or later with new people.
/// </para>
/// </remarks>
internal sealed class PeopleFile
{
    /// <summary>The columns the file must have, in the order a line's errors are sorted. The import of the org chart reads the others.</summary>
    public static readonly IReadOnlyList<string> Columns = [EmailColumn, FirstNameColumn, LastNameColumn, LanguageColumn];

    public const string EmailColumn = "email";

    public const string FirstNameColumn = "first_name";

    public const string LastNameColumn = "last_name";

    public const string LanguageColumn = "language";

    private static readonly InviteUserRequestValidator _validator = new();

    // The invitation's fields, as ValidationErrors names them.
    private static readonly (string Field, string Column)[] _columnsByField =
    [
        ("email", EmailColumn),
        ("firstName", FirstNameColumn),
        ("lastName", LastNameColumn),
        ("language", LanguageColumn),
    ];

    private PeopleFile(IReadOnlyList<PersonToInvite> toInvite, int alreadyUsers, IReadOnlyList<InvitationImportError> errors) =>
        (ToInvite, AlreadyUsers, Errors) = (toInvite, alreadyUsers, errors);

    /// <summary>The people to invite, in the order of their first lines. A person with an error on one of their lines isn't one of them.</summary>
    public IReadOnlyList<PersonToInvite> ToInvite { get; }

    /// <summary>How many of the file's people are users of the tenant already.</summary>
    public int AlreadyUsers { get; }

    /// <summary>The errors, by line, then column.</summary>
    public IReadOnlyList<InvitationImportError> Errors { get; }

    /// <summary>The valid addresses of <paramref name="rows"/>, trimmed: the ones to look for among the tenant's users.</summary>
    public static IReadOnlyCollection<string> Addresses(IEnumerable<CsvRow> rows) =>
        [.. rows.Select(row => row[EmailColumn].Trim()).Where(EmailAddress.IsValid).Distinct(EmailAddress.Comparer)];

    /// <summary>Reads <paramref name="rows"/>.</summary>
    /// <param name="rows">The file's rows, with every column of <see cref="Columns"/>.</param>
    /// <param name="isUser">Whether a user of the tenant has the address, whatever the case of its ASCII letters.</param>
    /// <param name="locales">The tenant's languages.</param>
    public static PeopleFile Read(IReadOnlyList<CsvRow> rows, Func<string, bool> isUser, TenantLocales locales)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(isUser);
        ArgumentNullException.ThrowIfNull(locales);

        var users = new HashSet<string>(EmailAddress.Comparer);
        var people = new Dictionary<string, Person>(EmailAddress.Comparer);
        var errors = new List<InvitationImportError>();
        foreach (var row in rows)
        {
            var language = row[LanguageColumn].Trim();
            var line = new InviteUserRequest(
                row[EmailColumn].Trim(), row[FirstNameColumn].Trim(), row[LastNameColumn].Trim(), language.Length == 0 ? null : language.ToLowerInvariant());
            var known = EmailAddress.IsValid(line.Email);
            if (known && isUser(line.Email))
            {
                users.Add(line.Email);
                continue;
            }

            var codes = known && people.TryGetValue(line.Email, out var person) ? CheckLaterLine(line, person.FirstLine, locales) : CheckFirstLine(line, locales);
            errors.AddRange(Columns.Where(codes.ContainsKey).Select(column => new InvitationImportError(row.Line, column, codes[column])));
            if (known)
            {
                people.TryAdd(line.Email, new Person(row.Line, line));
                people[line.Email].HasError |= codes.Count > 0;
            }
        }

        return new PeopleFile(
            [
                .. people.Values.Where(person => !person.HasError).OrderBy(person => person.Line).Select(person => new PersonToInvite(
                    person.Line, new Invitation(person.FirstLine.Email, person.FirstLine.FirstName, person.FirstLine.LastName, person.FirstLine.Language))),
            ],
            users.Count,
            errors);
    }

    // The code of each column that an invitation by hand would refuse.
    private static Dictionary<string, string> CheckFirstLine(InviteUserRequest line, TenantLocales locales)
    {
        var errors = new ValidationErrors();
        _validator.Validate(line, errors);

        var codes = new Dictionary<string, string>();
        foreach (var (field, column) in _columnsByField)
        {
            if (errors.Codes.TryGetValue(field, out var code))
            {
                codes.Add(column, code);
            }
        }

        if (line.Language is not null && !locales.Enabled.Contains(line.Language))
        {
            codes.TryAdd(LanguageColumn, IdentityErrors.InvitationLanguageNotEnabled.Code);
        }

        return codes;
    }

    // Each cell that isn't empty says what the first line says. A first line without a name has its own error already.
    private static Dictionary<string, string> CheckLaterLine(InviteUserRequest line, InviteUserRequest first, TenantLocales locales)
    {
        var codes = new Dictionary<string, string>();
        foreach (var (column, value, firstValue) in new[]
        {
            (FirstNameColumn, line.FirstName, first.FirstName),
            (LastNameColumn, line.LastName, first.LastName),
        })
        {
            if (value.Length > 0 && firstValue.Length > 0 && !string.Equals(value, firstValue, StringComparison.Ordinal))
            {
                codes.Add(column, IdentityErrors.InvitationConflictingLine);
            }
        }

        if (line.Language is not null && line.Language != first.Language)
        {
            codes.Add(
                LanguageColumn,
                !Locales.Supported.Contains(line.Language) ? IdentityErrors.InvitationLanguageNotSupported
                : !locales.Enabled.Contains(line.Language) ? IdentityErrors.InvitationLanguageNotEnabled.Code
                : IdentityErrors.InvitationConflictingLine);
        }

        return codes;
    }

    private sealed class Person(int line, InviteUserRequest firstLine)
    {
        public int Line { get; } = line;

        public InviteUserRequest FirstLine { get; } = firstLine;

        public bool HasError { get; set; }
    }
}

/// <summary>Someone a people file invites.</summary>
/// <param name="Line">Their first line in the file.</param>
/// <param name="Invitation">The invitation, from that line.</param>
internal sealed record PersonToInvite(int Line, Invitation Invitation);

/// <summary>An error of a people file: on which line and in which column, with a stable code the web app has a message for.</summary>
/// <param name="Line">The line, or <see langword="null"/> for an error of the whole file, or of the identity provider.</param>
/// <param name="Column">The column, or <see langword="null"/> for an error of the whole line or file.</param>
/// <param name="Code">The code: <c>csv.*</c>, <c>validation.*</c>, or that of the same refusal by hand (<c>identity.*</c>).</param>
internal sealed record InvitationImportError(int? Line, string? Column, string Code);
