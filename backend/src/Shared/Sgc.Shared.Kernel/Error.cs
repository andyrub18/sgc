using System.Text.RegularExpressions;

namespace Sgc.Shared.Kernel;

/// <summary>An expected failure, identified by a stable code such as <c>documents.version.not_editable</c>.</summary>
/// <remarks>
/// Users see the message that the web app keeps for <see cref="Code"/> in each language, so a code never changes meaning once it ships.
/// <see cref="Description"/> is English, for developers, and the API returns it to the client as the problem's <c>detail</c>.
/// </remarks>
public sealed partial record Error
{
    private Error(ErrorKind kind, string code, string description)
    {
        if (!IsValidCode(code))
        {
            throw new ArgumentException(
                $"Error code '{code}' must be lowercase dot-separated segments, such as 'documents.version.not_editable'.", nameof(code));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        Kind = kind;
        Code = code!;
        Description = description;
    }

    /// <summary>The kind of failure, which decides the HTTP status.</summary>
    public ErrorKind Kind { get; }

    /// <summary>The stable code: lowercase segments separated by dots, starting with the module (<c>documents.version.not_editable</c>).</summary>
    public string Code { get; }

    /// <summary>What went wrong, in English, for developers.</summary>
    /// <remarks>
    /// Returned to the client as the problem's <c>detail</c>, in every environment.
    /// Never put an exception message, SQL, or data the caller may not see in it.
    /// </remarks>
    public string Description { get; }

    /// <summary>Whether <paramref name="code"/> has the format of a code: lowercase segments separated by dots, at least two.</summary>
    public static bool IsValidCode(string? code) => code is not null && CodeFormat().IsMatch(code);

    /// <summary>The input breaks a rule.</summary>
    public static Error Invalid(string code, string description) => new(ErrorKind.Invalid, code, description);

    /// <summary>The resource doesn't exist, or the caller may not know that it exists.</summary>
    public static Error NotFound(string code, string description) => new(ErrorKind.NotFound, code, description);

    /// <summary>The resource's current state doesn't allow the operation.</summary>
    public static Error Conflict(string code, string description) => new(ErrorKind.Conflict, code, description);

    /// <summary>The caller may see the resource but may not do this to it.</summary>
    public static Error Forbidden(string code, string description) => new(ErrorKind.Forbidden, code, description);

    /// <summary>
    /// A service SGC depends on failed or couldn't be reached, so the operation may not have completed: trying again later may work.
    /// It may also have taken effect, if the answer was lost, so an operation retried this way must be safe to repeat.
    /// </summary>
    public static Error Unavailable(string code, string description) => new(ErrorKind.Unavailable, code, description);

    [GeneratedRegex(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$")]
    private static partial Regex CodeFormat();
}
