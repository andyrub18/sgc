using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Infrastructure.Http;

/// <summary>Turns an <see cref="Error"/> into an RFC 9457 problem details response.</summary>
public static class ErrorResponses
{
    /// <summary>The problem details member that carries the stable error code. Every SGC problem response has one.</summary>
    public const string CodeMember = "code";

    /// <summary>
    /// The problem response for <paramref name="error"/>: its kind gives the status (400, 404, 409, 403 or 503),
    /// its description the <c>detail</c>, and its code the <c>code</c> member.
    /// </summary>
    public static ProblemHttpResult ToProblem(this Error error)
    {
        ArgumentNullException.ThrowIfNull(error);

        return TypedResults.Problem(
            detail: error.Description,
            statusCode: StatusCodeOf(error.Kind),
            extensions: new Dictionary<string, object?> { [CodeMember] = error.Code });
    }

    private static int StatusCodeOf(ErrorKind kind) => kind switch
    {
        ErrorKind.Invalid => StatusCodes.Status400BadRequest,
        ErrorKind.NotFound => StatusCodes.Status404NotFound,
        ErrorKind.Conflict => StatusCodes.Status409Conflict,
        ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
        ErrorKind.Unavailable => StatusCodes.Status503ServiceUnavailable,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown error kind."),
    };
}
