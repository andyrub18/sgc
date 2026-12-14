using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Tests.Http;

namespace Sgc.Shared.Tests.Validation;

public sealed class RequestValidationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnInvalidRequest_IsA400Problem_WithEachFieldsCode_AndTheHandlerDoesNotRun()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        var response = await api.Client.PostAsJsonAsync("/api/rename", new { displayName = "x", priority = 9 }, Ct);
        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status400BadRequest);

        Assert.Equal(ValidationCodes.Failed, problem.GetProperty("code").GetString());
        Assert.Equal([("displayName", ValidationCodes.Length), ("priority", ValidationCodes.Range)], FieldCodes(problem));
        Assert.Equal(0, handled);
    }

    [Fact]
    public async Task AValidatedArgument_AfterOtherParameters_IsValidated()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        var response = await api.Client.PostAsJsonAsync("/api/rename-later", new { displayName = "x", priority = 3 }, Ct);
        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status400BadRequest);

        Assert.Equal([("displayName", ValidationCodes.Length)], FieldCodes(problem));
        Assert.Equal(0, handled);
    }

    [Fact]
    public async Task EveryValidatedArgument_IsValidated_IntoOneErrorMap()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        var response = await api.Client.PostAsJsonAsync("/api/rename-page?size=500", new { displayName = "x", priority = 3 }, Ct);
        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status400BadRequest);

        Assert.Equal([("displayName", ValidationCodes.Length), ("size", ValidationCodes.Range)], FieldCodes(problem));
        Assert.Equal(0, handled);
    }

    [Fact]
    public async Task ANullableStructArgument_IsValidatedAsItsStruct()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        var response = await api.Client.PostAsJsonAsync("/api/rate", new { stars = 9 }, Ct);
        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status400BadRequest);

        Assert.Equal([("stars", ValidationCodes.Range)], FieldCodes(problem));
        Assert.Equal(0, handled);
    }

    [Fact]
    public async Task AnOptionalBodyThatWasNotSent_IsNotValidated()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        var response = await api.Client.PostAsync("/api/rename-optional", content: null, Ct);

        Assert.Equal(StatusCodes.Status204NoContent, (int)response.StatusCode);
        Assert.Equal(1, handled);
    }

    [Fact]
    public async Task FindUnvalidatedEndpoints_ReportsAValidatedRequestOutsideAValidatedGroup()
    {
        await using var api = await StartAsync(() => { });

        var unvalidated = RequestValidationExtensions.FindUnvalidatedEndpoints(
            api.Services.GetRequiredService<EndpointDataSource>().Endpoints, api.Services);

        Assert.Equal(["HTTP: POST /outside"], unvalidated);
    }

    [Fact]
    public async Task AValidRequest_ReachesTheHandler()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        var response = await api.Client.PostAsJsonAsync("/api/rename", new { displayName = "Quality", priority = 3 }, Ct);

        Assert.Equal(StatusCodes.Status204NoContent, (int)response.StatusCode);
        Assert.Equal(1, handled);
    }

    [Fact]
    public async Task ARequestWithoutAValidator_ReachesTheHandler()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        var response = await api.Client.PostAsJsonAsync("/api/note", new { text = "" }, Ct);

        Assert.Equal(StatusCodes.Status204NoContent, (int)response.StatusCode);
        Assert.Equal(1, handled);
    }

    // A member whose constructor parameter has no default is required, as the OpenAPI document says, even when null is a valid value.
    [Fact]
    public async Task ARequiredMemberTheBodyLeavesOut_GetsTheRequiredCode_TogetherWithTheValidatorsErrors()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        var response = await api.Client.PostAsJsonAsync("/api/place", new { priority = 9 }, Ct);
        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status400BadRequest);

        Assert.Equal(ValidationCodes.Failed, problem.GetProperty("code").GetString());
        Assert.Equal([("parent", ValidationCodes.Required), ("priority", ValidationCodes.Range)], FieldCodes(problem));
        Assert.Equal(0, handled);
    }

    [Theory]
    [InlineData("""{ "parent": null, "priority": 3 }""")]
    [InlineData("""{ "PARENT": "dg", "Priority": 3 }""")]
    [InlineData("""{ "parent": "dg", "priority": 3, "note": null }""")]
    public async Task ARequiredMemberSentAsNull_InAnyCase_OrAMemberWithADefaultLeftOut_ReachesTheHandler(string json)
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);
        using var body = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        var response = await api.Client.PostAsync("/api/place", body, Ct);

        Assert.Equal(StatusCodes.Status204NoContent, (int)response.StatusCode);
        Assert.Equal(1, handled);
    }

    [Fact]
    public async Task ARequiredMemberTheBodyLeavesOut_IsRefused_OnAnEndpointWithoutAValidator()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);

        var response = await api.Client.PostAsJsonAsync("/api/note", new { }, Ct);
        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status400BadRequest);

        Assert.Equal([("text", ValidationCodes.Required)], FieldCodes(problem));
        Assert.Equal(0, handled);
    }

    // Binding reads the body in its charset, and the check reads it the same way.
    [Theory]
    [InlineData("""{ "parent": null, "priority": 3 }""", StatusCodes.Status204NoContent)]
    [InlineData("""{ "priority": 3 }""", StatusCodes.Status400BadRequest)]
    public async Task ABodyInUtf16_IsCheckedAsItWasBound(string json, int status)
    {
        await using var api = await StartAsync(() => { });
        using var body = new StringContent(json, System.Text.Encoding.Unicode, "application/json");

        var response = await api.Client.PostAsync("/api/place", body, Ct);

        Assert.Equal(status, (int)response.StatusCode);
    }

    // Kept in memory to be read twice, never on disk: a longer body is refused before the handler.
    [Fact]
    public async Task ABodyLongerThanTheLimit_IsRefusedWith413()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);
        var json = $$"""{ "parent": "{{new string('p', RequestValidationExtensions.MaxBodyLength)}}", "priority": 3 }""";
        using var body = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        var response = await api.Client.PostAsync("/api/place", body, Ct);

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status413RequestEntityTooLarge);
        Assert.StartsWith("http.", problem.GetProperty("code").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, handled);
    }

    // Binding skips an unknown member without decoding its name, which the check can't do: it answers as binding does for a body it can't read.
    [Fact]
    public async Task ABodyWithAnUnknownMemberWhoseNameIsntUtf8_GetsBadRequest_NotAServerError()
    {
        var handled = 0;
        await using var api = await StartAsync(() => handled++);
        byte[] json = [.. "{ \"parent\": null, \"priority\": 3, \""u8, 0xFF, 0xFE, .. "\": 1 }"u8];
        using var body = new ByteArrayContent(json);
        body.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");

        var response = await api.Client.PostAsync("/api/place", body, Ct);

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status400BadRequest);
        Assert.Equal("http.bad_request", problem.GetProperty("code").GetString());
        Assert.Equal(0, handled);
    }

    [Fact]
    public async Task FindEndpointsWithoutValidationProblem_ReportsAnEndpointWithARequiredMemberOrAValidatorThatDoesntDeclareIt()
    {
        await using var api = await StartAsync(() => { });

        var undeclared = RequestValidationExtensions.FindEndpointsWithoutValidationProblem(
            api.Services.GetRequiredService<EndpointDataSource>().Endpoints, api.Services).ToList();

        Assert.Contains("HTTP: POST /api/note", undeclared);
        Assert.Contains("HTTP: POST /api/rename", undeclared);
        Assert.DoesNotContain("HTTP: POST /api/declared", undeclared);
        Assert.DoesNotContain("HTTP: POST /outside", undeclared);
    }

    [Fact]
    public void AddRequestValidators_RegistersEachValidatorOnce()
    {
        using var provider = new ServiceCollection()
            .AddRequestValidators(typeof(RequestValidationTests).Assembly)
            .AddRequestValidators(typeof(RequestValidationTests).Assembly)
            .BuildServiceProvider();

        Assert.IsType<RenameRequestValidator>(Assert.Single(provider.GetServices<IRequestValidator<RenameRequest>>()));
        Assert.Empty(provider.GetServices<IRequestValidator<NoteRequest>>());
    }

    private static List<(string Field, string? Code)> FieldCodes(JsonElement problem) =>
        [.. problem.GetProperty("errors").EnumerateObject().Select(field => (field.Name, Assert.Single(field.Value.EnumerateArray()).GetString())).Order()];

    // A route group with request validation, as a module maps it.
    private static Task<TestApi> StartAsync(Action handle) => TestApi.StartAsync(
        app =>
        {
            var api = app.MapGroup("/api").WithRequestValidation();
            api.MapPost("/rename", (RenameRequest request) =>
            {
                handle();
                return TypedResults.NoContent();
            });
            api.MapPost("/note", (NoteRequest request) =>
            {
                handle();
                return TypedResults.NoContent();
            });
            api.MapPost("/rename-later", (HttpContext context, ILoggerFactory loggers, RenameRequest request) =>
            {
                handle();
                return TypedResults.NoContent();
            });
            api.MapPost("/rename-page", ([AsParameters] PageQuery page, RenameRequest request) =>
            {
                handle();
                return TypedResults.NoContent();
            });
            api.MapPost("/rate", (Rating? rating) =>
            {
                handle();
                return TypedResults.NoContent();
            });
            api.MapPost("/place", (PlaceRequest request) =>
            {
                handle();
                return TypedResults.NoContent();
            });
            api.MapPost("/declared", (PlaceRequest request) => TypedResults.NoContent()).ProducesValidationProblem();
            api.MapPost("/rename-optional", (RenameRequest? request = null) =>
            {
                handle();
                return TypedResults.NoContent();
            });

            // Mapped outside the validated group, so RenameRequest's validator would never run here.
            app.MapPost("/outside", (RenameRequest request) => TypedResults.NoContent());
        },
        configureServices: services => services.AddRequestValidators(typeof(RequestValidationTests).Assembly));

    internal sealed record RenameRequest(string? DisplayName, int Priority);

    internal sealed record NoteRequest(string? Text);

    // A null parent is valid, so only the body says whether the client left it out. A note may be left out.
    internal sealed record PlaceRequest(string? Parent, int Priority, string? Note = null);

    internal sealed record PageQuery(int Size);

    internal readonly record struct Rating(int Stars);

    internal sealed class PageQueryValidator : IRequestValidator<PageQuery>
    {
        public void Validate(PageQuery request, ValidationErrors errors) => errors.Range(nameof(request.Size), request.Size, 1, 100);
    }

    internal sealed class PlaceRequestValidator : IRequestValidator<PlaceRequest>
    {
        public void Validate(PlaceRequest request, ValidationErrors errors) => errors.Range(nameof(request.Priority), request.Priority, 1, 5);
    }

    internal sealed class RatingValidator : IRequestValidator<Rating>
    {
        public void Validate(Rating request, ValidationErrors errors) => errors.Range(nameof(request.Stars), request.Stars, 1, 5);
    }

    internal sealed class RenameRequestValidator : IRequestValidator<RenameRequest>
    {
        public void Validate(RenameRequest request, ValidationErrors errors) => errors
            .Required(nameof(request.DisplayName), request.DisplayName)
            .Length(nameof(request.DisplayName), request.DisplayName, 2, 80)
            .Range(nameof(request.Priority), request.Priority, 1, 5);
    }
}
