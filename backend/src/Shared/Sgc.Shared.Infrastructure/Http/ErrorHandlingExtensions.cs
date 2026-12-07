using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Sgc.Shared.Infrastructure.Http;

/// <summary>Error responses for the whole API: RFC 9457 problem details, each with a <c>code</c>, and no internals outside Development.</summary>
public static partial class ErrorHandlingExtensions
{
    /// <summary>
    /// Registers the problem details service. A problem without a <c>code</c> (a status the framework set, such as 404 for an unknown route)
    /// gets one from its status: <c>http.not_found</c>, <c>http.internal_server_error</c>…
    /// </summary>
    /// <remarks>
    /// The default code is added after every other <c>AddProblemDetails</c> configuration, whatever the order of the calls,
    /// so another <c>CustomizeProblemDetails</c> neither removes it nor gets removed.
    /// </remarks>
    public static IServiceCollection AddErrorHandling(this IServiceCollection services) =>
        services
            .AddProblemDetails()
            .PostConfigure<ProblemDetailsOptions>(options =>
            {
                var customize = options.CustomizeProblemDetails;
                options.CustomizeProblemDetails = context =>
                {
                    customize?.Invoke(context);
                    context.ProblemDetails.Extensions.TryAdd(
                        ErrorResponses.CodeMember,
                        DefaultCode(context.ProblemDetails.Status ?? context.HttpContext.Response.StatusCode));
                };
            });

    /// <summary>
    /// Adds the error middleware. Put it first in the pipeline.
    /// Outside Development, an unhandled exception becomes a 500 problem without its message or stack trace
    /// (a <see cref="BadHttpRequestException"/> keeps its own status). In Development, the developer exception page shows the details.
    /// An error status with an empty body, such as 404 for an unknown route, gets a problem body.
    /// </summary>
    public static IApplicationBuilder UseErrorHandling(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // Without it, Development would quietly answer in plain text and Production would fail at startup. Fail the same way everywhere.
        if (app.ApplicationServices.GetService<IProblemDetailsService>() is null)
        {
            throw new InvalidOperationException("UseErrorHandling() needs services.AddErrorHandling().");
        }

        if (!app.ApplicationServices.GetRequiredService<IHostEnvironment>().IsDevelopment())
        {
            app.UseExceptionHandler(new ExceptionHandlerOptions
            {
                StatusCodeSelector = exception => exception is BadHttpRequestException badRequest
                    ? badRequest.StatusCode
                    : StatusCodes.Status500InternalServerError,
            });
        }

        return app.UseStatusCodePages();
    }

    /// <summary>The code of a problem that has none: <c>http.</c> and the status's reason phrase in snake_case.</summary>
    internal static string DefaultCode(int statusCode) =>
        ReasonPhrases.GetReasonPhrase(statusCode) is { Length: > 0 } phrase
            ? "http." + NonAlphanumeric().Replace(phrase.ToLowerInvariant(), "_").Trim('_')
            : "http.error";

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlphanumeric();
}
