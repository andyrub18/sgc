using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Http;

public sealed class ErrorHandlingTests
{
    private const string Secret = "connection string with a password";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ErrorKind.Invalid, StatusCodes.Status400BadRequest)]
    [InlineData(ErrorKind.NotFound, StatusCodes.Status404NotFound)]
    [InlineData(ErrorKind.Conflict, StatusCodes.Status409Conflict)]
    [InlineData(ErrorKind.Forbidden, StatusCodes.Status403Forbidden)]
    [InlineData(ErrorKind.Unavailable, StatusCodes.Status503ServiceUnavailable)]
    public void ToProblem_TakesTheStatusFromTheKind_AndCarriesTheCode(ErrorKind kind, int status)
    {
        var problem = ErrorOf(kind).ToProblem();

        Assert.Equal(status, problem.StatusCode);
        Assert.Equal("things.thing.failed", problem.ProblemDetails.Extensions[ErrorResponses.CodeMember]);
        Assert.Equal("The thing failed.", problem.ProblemDetails.Detail);
    }

    [Fact]
    public async Task AnErrorProblem_IsProblemJson_WithItsCodeAndATraceId()
    {
        await using var api = await TestApi.StartAsync(app => app.MapGet("/thing", () => ErrorOf(ErrorKind.Conflict).ToProblem()));

        var problem = await TestApi.ReadProblemAsync(await api.Client.GetAsync("/thing", Ct), StatusCodes.Status409Conflict);

        Assert.Equal("things.thing.failed", problem.GetProperty("code").GetString());
        Assert.Equal("The thing failed.", problem.GetProperty("detail").GetString());
        Assert.Equal(StatusCodes.Status409Conflict, problem.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task AnUnhandledException_OutsideDevelopment_IsA500Problem_WithoutItsDetails()
    {
        await using var api = await TestApi.StartAsync(app => app.MapGet("/boom", string () => throw new InvalidOperationException(Secret)));

        var response = await api.Client.GetAsync("/boom", Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status500InternalServerError);

        Assert.Equal("http.internal_server_error", problem.GetProperty("code").GetString());
        Assert.DoesNotContain(Secret, body, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(InvalidOperationException), body, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(ErrorHandlingTests), body, StringComparison.Ordinal); // no stack frame
    }

    [Fact]
    public async Task AnUnhandledException_InDevelopment_ShowsItsDetails()
    {
        await using var api = await TestApi.StartAsync(
            app => app.MapGet("/boom", string () => throw new InvalidOperationException(Secret)),
            environment: "Development");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/boom") { Headers = { Accept = { new MediaTypeWithQualityHeaderValue("application/json") } } };

        var response = await api.Client.SendAsync(request, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status500InternalServerError);

        Assert.Equal("http.internal_server_error", problem.GetProperty("code").GetString());
        Assert.Contains(Secret, body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")] // where minimal APIs throw on a bad request instead of answering 400 themselves
    public async Task MalformedJson_IsA400Problem(string environment)
    {
        await using var api = await TestApi.StartAsync(app => app.MapPost("/things", (Thing thing) => thing.Name), environment);
        using var content = new StringContent("{ not json", Encoding.UTF8, "application/json");

        var problem = await TestApi.ReadProblemAsync(await api.Client.PostAsync("/things", content, Ct), StatusCodes.Status400BadRequest);

        Assert.Equal("http.bad_request", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task ABadRequestException_OutsideDevelopment_KeepsItsStatus()
    {
        await using var api = await TestApi.StartAsync(app => app.MapGet(
            "/upload", string () => throw new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge)));

        var problem = await TestApi.ReadProblemAsync(await api.Client.GetAsync("/upload", Ct), StatusCodes.Status413PayloadTooLarge);

        Assert.Equal(ErrorHandlingExtensions.DefaultCode(StatusCodes.Status413PayloadTooLarge), problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AnUnknownRoute_IsA404Problem()
    {
        await using var api = await TestApi.StartAsync(_ => { });

        var problem = await TestApi.ReadProblemAsync(await api.Client.GetAsync("/nowhere", Ct), StatusCodes.Status404NotFound);

        Assert.Equal("http.not_found", problem.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnotherProblemDetailsCustomization_KeepsTheDefaultCode_InEitherOrder(bool otherFirst)
    {
        var services = new ServiceCollection();
        if (otherFirst)
        {
            services.AddProblemDetails(CustomizeOther);
        }

        services.AddErrorHandling();
        if (!otherFirst)
        {
            services.AddProblemDetails(CustomizeOther);
        }

        using var provider = services.BuildServiceProvider();
        var problem = new ProblemDetails { Status = StatusCodes.Status404NotFound };
        provider.GetRequiredService<IOptions<ProblemDetailsOptions>>().Value.CustomizeProblemDetails!(
            new ProblemDetailsContext { HttpContext = new DefaultHttpContext(), ProblemDetails = problem });

        Assert.Equal("http.not_found", problem.Extensions[ErrorResponses.CodeMember]);
        Assert.Equal("kept", problem.Extensions["other"]);

        static void CustomizeOther(ProblemDetailsOptions options) =>
            options.CustomizeProblemDetails = context => context.ProblemDetails.Extensions["other"] = "kept";
    }

    [Fact]
    public void UseErrorHandling_WithoutAddErrorHandling_Throws()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();

        var error = Assert.Throws<InvalidOperationException>(() => new ApplicationBuilder(provider).UseErrorHandling());
        Assert.Contains(nameof(ErrorHandlingExtensions.AddErrorHandling), error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(StatusCodes.Status401Unauthorized, "http.unauthorized")]
    [InlineData(StatusCodes.Status404NotFound, "http.not_found")]
    [InlineData(StatusCodes.Status500InternalServerError, "http.internal_server_error")]
    [InlineData(StatusCodes.Status418ImATeapot, "http.i_m_a_teapot")]
    [InlineData(599, "http.error")]
    public void DefaultCode_IsTheReasonPhraseInSnakeCase(int status, string code)
    {
        Assert.Equal(code, ErrorHandlingExtensions.DefaultCode(status));
    }

    private static Error ErrorOf(ErrorKind kind) => kind switch
    {
        ErrorKind.Invalid => Error.Invalid("things.thing.failed", "The thing failed."),
        ErrorKind.NotFound => Error.NotFound("things.thing.failed", "The thing failed."),
        ErrorKind.Conflict => Error.Conflict("things.thing.failed", "The thing failed."),
        ErrorKind.Forbidden => Error.Forbidden("things.thing.failed", "The thing failed."),
        ErrorKind.Unavailable => Error.Unavailable("things.thing.failed", "The thing failed."),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    internal sealed record Thing(string Name);
}
