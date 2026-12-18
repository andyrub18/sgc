using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Http;

/// <summary>The API conventions (task C6): CSRF header, API groups, strongly-typed ids over HTTP, and the OpenAPI document.</summary>
public sealed class ApiConventionsTests
{
    private static readonly ThingId _id = ThingId.New();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ApiGroup_RefusesARequestWithoutTheCsrfHeader_BeforeTheHandler()
    {
        var handled = 0;
        await using var api = await StartAsync(onHandled: () => handled++);

        var response = await api.Client.GetAsync(new Uri($"/api/v1/things/{_id}", UriKind.Relative), Ct);

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status403Forbidden);
        Assert.Equal("csrf.header_missing", problem.GetProperty("code").GetString());
        Assert.Equal(0, handled);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("true")]
    [InlineData("")]
    public async Task ApiGroup_RefusesAnyOtherCsrfHeaderValue(string value)
    {
        await using var api = await StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/things/{_id}");
        request.Headers.TryAddWithoutValidation("X-CSRF", value);

        var response = await api.Client.SendAsync(request, Ct);

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status403Forbidden);
        Assert.Equal("csrf.header_missing", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task ApiGroup_RefusesAForgedRequest_BeforeValidatingIt()
    {
        await using var api = await StartAsync();

        var response = await api.Client.PostAsJsonAsync("/api/v1/things", new { owner = _id.ToString(), name = "x" }, Ct);

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status403Forbidden);
        Assert.Equal("csrf.header_missing", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task ApiGroup_ValidatesARequestWithTheCsrfHeader()
    {
        await using var api = await StartAsync();

        var response = await SendAsync(api, HttpMethod.Post, "/api/v1/things", new { owner = _id.ToString(), name = "x" });

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status400BadRequest);
        Assert.Equal(ValidationCodes.Failed, problem.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("Things")]
    [InlineData("")]
    [InlineData("1things")]
    [InlineData("things/{id}")]
    [InlineData("-things")]
    public void MapApiGroup_RefusesAResourceThatIsNotARouteSegment(string resource)
    {
        var app = WebApplication.CreateBuilder().Build();

        Assert.Throws<ArgumentException>(() => app.MapApiGroup(resource));
    }

    [Fact]
    public async Task StronglyTypedIds_BindFromTheRouteAndTheQueryString_AndAreWrittenAsUuidStrings()
    {
        await using var api = await StartAsync();

        foreach (var path in (string[])[$"/api/v1/things/{_id}", $"/api/v1/things?owner={_id}"])
        {
            var response = await SendAsync(api, HttpMethod.Get, path);

            Assert.Equal(StatusCodes.Status200OK, (int)response.StatusCode);
            using var thing = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            Assert.Equal(_id.ToString(), thing.RootElement.GetProperty("id").GetString());
        }
    }

    [Theory]
    [InlineData("not-a-uuid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("0193a6e47c1d7f008000000000000001")]
    [InlineData("{0193a6e4-7c1d-7f00-8000-000000000001}")]
    [InlineData(" 0193a6e4-7c1d-7f00-8000-000000000001")]
    public async Task StronglyTypedIds_InTheRoute_AreANonEmptyUuidWithHyphens(string text)
    {
        var handled = 0;
        await using var api = await StartAsync(onHandled: () => handled++);

        var response = await SendAsync(api, HttpMethod.Get, $"/api/v1/things/{Uri.EscapeDataString(text)}");

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status400BadRequest);
        Assert.Equal("http.bad_request", problem.GetProperty("code").GetString());
        Assert.Equal(0, handled);
    }

    // RFC 9562: a UUID's digits may be in either case. SGC writes them in lowercase.
    [Fact]
    public async Task StronglyTypedIds_AreReadInEitherCase_AndWrittenInLowercase()
    {
        await using var api = await StartAsync();

        var response = await SendAsync(api, HttpMethod.Get, $"/api/v1/things/{_id.ToString().ToUpperInvariant()}");

        Assert.Equal(StatusCodes.Status200OK, (int)response.StatusCode);
        using var thing = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(_id.ToString(), thing.RootElement.GetProperty("id").GetString());
    }

    [Fact]
    public async Task StronglyTypedIds_InJson_AreReadFromUuidStrings()
    {
        await using var api = await StartAsync();

        var response = await SendAsync(api, HttpMethod.Post, "/api/v1/things", new { owner = _id.ToString(), name = "Acme" });

        Assert.Equal(StatusCodes.Status200OK, (int)response.StatusCode);
        Assert.Equal($$"""{"id":"{{_id}}","name":"Acme"}""", await response.Content.ReadAsStringAsync(Ct));
    }

    // In Production a 500 hides its cause, so this also shows that a bad id isn't an unhandled exception.
    [Theory]
    [InlineData("\"00000000-0000-0000-0000-000000000000\"")]
    [InlineData("\"not-a-uuid\"")]
    [InlineData("{ \"value\": \"0193a6e4-7c1d-7f00-8000-000000000001\" }")]
    [InlineData("42")]
    [InlineData("null")]
    public async Task StronglyTypedIds_InJson_RefuseAnythingButANonEmptyUuidString(string owner)
    {
        var handled = 0;
        await using var api = await StartAsync(onHandled: () => handled++);
        using var body = new StringContent($$"""{ "owner": {{owner}}, "name": "Acme" }""", Encoding.UTF8, "application/json");

        var response = await SendAsync(api, HttpMethod.Post, "/api/v1/things", body);

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status400BadRequest);
        Assert.Equal("http.bad_request", problem.GetProperty("code").GetString());
        Assert.Equal(0, handled);
    }

    // A required member that the body leaves out gets the required code (WithRequestValidation), an id like any other.
    [Fact]
    public async Task RequiredId_GivesAnIdThatTheBodyLeftOut_TheRequiredCode()
    {
        var handled = 0;
        await using var api = await StartAsync(onHandled: () => handled++);

        var response = await SendAsync(api, HttpMethod.Post, "/api/v1/things", new { name = "Acme" });

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status400BadRequest);
        Assert.Equal(ValidationCodes.Failed, problem.GetProperty("code").GetString());
        Assert.Equal(ValidationCodes.Required, problem.GetProperty("errors").GetProperty("owner")[0].GetString());
        Assert.Equal(0, handled);
    }

    [Fact]
    public async Task StronglyTypedIds_InCollectionsAndAsDictionaryKeys_AreUuidStrings()
    {
        await using var api = await StartAsync();
        var (first, second) = (ThingId.New(), ThingId.New());
        var bundle = $$$"""{"things":["{{{first}}}","{{{second}}}"],"byName":{"acme":"{{{first}}}"},"names":{"{{{second}}}":"Beta"}}""";
        using var body = new StringContent(bundle, Encoding.UTF8, "application/json");

        var response = await SendAsync(api, HttpMethod.Post, "/api/v1/things/bundle", body);

        Assert.Equal(StatusCodes.Status200OK, (int)response.StatusCode);
        Assert.Equal(bundle, await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task StronglyTypedIds_BindFromARepeatedQueryParameter()
    {
        await using var api = await StartAsync();
        var (first, second) = (ThingId.New(), ThingId.New());

        var response = await SendAsync(api, HttpMethod.Get, $"/api/v1/things/many?ids={first}&ids={second}");

        Assert.Equal(StatusCodes.Status200OK, (int)response.StatusCode);
        Assert.Equal($$"""["{{first}}","{{second}}"]""", await response.Content.ReadAsStringAsync(Ct));
    }

    [Theory]
    [InlineData("3", StatusCodes.Status200OK)]
    [InlineData("\"3\"", StatusCodes.Status400BadRequest)]
    public async Task Numbers_InJson_AreReadOnlyFromJsonNumbers(string priority, int status)
    {
        await using var api = await StartAsync();
        using var body = new StringContent($$"""{ "owner": "{{_id}}", "name": "Acme", "priority": {{priority}} }""", Encoding.UTF8, "application/json");

        var response = await SendAsync(api, HttpMethod.Post, "/api/v1/things", body);

        Assert.Equal(status, (int)response.StatusCode);
    }

    [Fact]
    public async Task Enums_InJson_AreReadAndWrittenAsTheirCamelCaseNames()
    {
        await using var api = await StartAsync();

        var response = await SendAsync(api, HttpMethod.Post, "/api/v1/things/sized", new { size = "extraLarge" });

        Assert.Equal(StatusCodes.Status200OK, (int)response.StatusCode);
        Assert.Equal("""{"size":"extraLarge"}""", await response.Content.ReadAsStringAsync(Ct));
    }

    // A number would name another member once the enum's members are reordered.
    [Theory]
    [InlineData("1")]
    [InlineData("\"1\"")]
    [InlineData("\"huge\"")]
    public async Task Enums_InJson_RefuseNumbersAndUnknownNames(string size)
    {
        await using var api = await StartAsync();
        using var body = new StringContent($$"""{ "size": {{size}} }""", Encoding.UTF8, "application/json");

        var response = await SendAsync(api, HttpMethod.Post, "/api/v1/things/sized", body);

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status400BadRequest);
        Assert.Equal("http.bad_request", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Instants_InJson_AreReadWithTheirOffset_AndWrittenWithIt()
    {
        await using var api = await StartAsync();
        using var body = new StringContent(
            """{ "at": "2026-12-14T09:30:00.123456-05:00", "until": "2026-12-15T00:00:00Z" }""", Encoding.UTF8, "application/json");
        using var withoutUntil = new StringContent("""{ "at": "2026-12-14T09:30:00+01:00", "until": null }""", Encoding.UTF8, "application/json");

        var response = await SendAsync(api, HttpMethod.Post, "/api/v1/things/scheduled", body);
        var withoutUntilResponse = await SendAsync(api, HttpMethod.Post, "/api/v1/things/scheduled", withoutUntil);

        Assert.Equal(StatusCodes.Status200OK, (int)response.StatusCode);
        Assert.Equal("""{"at":"2026-12-14T09:30:00.123456-05:00","until":"2026-12-15T00:00:00+00:00"}""", await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(StatusCodes.Status200OK, (int)withoutUntilResponse.StatusCode);
        Assert.Equal("""{"at":"2026-12-14T09:30:00+01:00","until":null}""", await withoutUntilResponse.Content.ReadAsStringAsync(Ct));
    }

    // Without its offset, an instant would be read in the server's time zone (Phase 1 task B4).
    [Theory]
    [InlineData("\"2026-12-14\"")]
    [InlineData("\"2026-12-14T09:30:00\"")]
    [InlineData("\"2026-12-14T09:30:00.5\"")]
    [InlineData("\"2026-02-30T09:30:00Z\"")]
    [InlineData("\"2026-12-14 09:30:00Z\"")]
    [InlineData("\"-05:00\"")]
    [InlineData("\"\"")]
    [InlineData("1765722600")]
    [InlineData("null")]
    public async Task Instants_InJson_RefuseADateAlone_ATimeWithoutAnOffset_AndAnythingButAnInstant(string at)
    {
        await using var api = await StartAsync();
        using var body = new StringContent($$"""{ "at": {{at}} }""", Encoding.UTF8, "application/json");

        var response = await SendAsync(api, HttpMethod.Post, "/api/v1/things/scheduled", body);

        var problem = await TestApi.ReadProblemAsync(response, StatusCodes.Status400BadRequest);
        Assert.Equal("http.bad_request", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task OpenApiDocument_DescribesInstantsAsDateTimeStrings()
    {
        var document = await DocumentAsync();

        var scheduled = document["components"]!["schemas"]!["Scheduled"]!["properties"]!;
        Assert.Equal("""{"type":"string","format":"date-time"}""", scheduled["at"]!.ToJsonString());
        Assert.Equal("""{"type":["null","string"],"format":"date-time"}""", scheduled["until"]!.ToJsonString());
    }

    [Fact]
    public async Task OpenApiDocument_ListsAnEnumsCamelCaseNames()
    {
        var document = await DocumentAsync();

        var size = document["components"]!["schemas"]!["ThingSize"]!;
        Assert.Equal(["small", "extraLarge"], size["enum"]!.AsArray().Select(name => (string?)name));
    }

    [Fact]
    public async Task OpenApiDocument_DescribesAnEnumWhoseFirstUseIsNullable_WithItsNamesOnly_AndTheNullableUseAsNullOrTheEnum()
    {
        // Every use of an enum shares its component, so the first one met, here a nullable property, must not make it nullable everywhere:
        // a client generated from the document would take null as one of its names.
        var document = await DocumentAsync();
        var schemas = document["components"]!["schemas"]!;

        Assert.Equal(["low", "high"], schemas["ThingGrade"]!["enum"]!.AsArray().Select(name => (string?)name));
        var grade = schemas["Graded"]!["properties"]!["grade"]!["oneOf"]!.AsArray();
        Assert.Equal(["null", null], grade.Select(option => (string?)option!["type"]));
        Assert.Equal("#/components/schemas/ThingGrade", (string?)grade[1]!["$ref"]);
        Assert.Equal("#/components/schemas/ThingGrade", (string?)schemas["Graded"]!["properties"]!["other"]!["$ref"]);

        // A nullable member with a default value is described inline, with its own schema, so that one lists null.

        // A nullable member with a default value is one too, even when it's the enum's first use.
        Assert.Equal(["light", "dark"], schemas["ThingShade"]!["enum"]!.AsArray().Select(name => (string?)name));
        var shade = schemas["Graded"]!["properties"]!["shade"]!["oneOf"]!.AsArray();
        Assert.Equal(["null", null], shade.Select(option => (string?)option!["type"]));
        Assert.Equal("#/components/schemas/ThingShade", (string?)shade[1]!["$ref"]);
    }

    [Fact]
    public async Task OpenApiDocument_DescribesIdsAsUuidStrings()
    {
        var document = await DocumentAsync();

        var thingId = document["components"]!["schemas"]!["ThingId"]!;
        Assert.Equal("string", (string?)thingId["type"]);
        Assert.Equal("uuid", (string?)thingId["format"]);
        Assert.Null(thingId["properties"]);
        Assert.Equal("#/components/schemas/ThingId", (string?)document["components"]!["schemas"]!["Thing"]!["properties"]!["id"]!["$ref"]);

        foreach (var (path, name) in (ReadOnlySpan<(string, string)>)[("/api/v1/things/{id}", "id"), ("/api/v1/things", "owner")])
        {
            var parameter = document["paths"]![path]!["get"]!["parameters"]!.AsArray().Single(parameter => (string?)parameter!["name"] == name)!;
            Assert.Equal("string", (string?)parameter["schema"]!["type"]);
            Assert.Equal("uuid", (string?)parameter["schema"]!["format"]);
        }
    }

    [Fact]
    public async Task OpenApiDocument_DescribesAnIdWhoseFirstUseIsNullable_AsAUuidString_AndTheNullableUseAsNullOrTheId()
    {
        // Every use of an id type shares its component, so the first one met, here a nullable property, must not make it nullable everywhere.
        var document = await DocumentAsync();
        var schemas = document["components"]!["schemas"]!;

        Assert.Equal(JsonValueKind.String, schemas["LinkId"]!["type"]!.GetValueKind());
        Assert.Equal(("string", "uuid"), ((string?)schemas["LinkId"]!["type"], (string?)schemas["LinkId"]!["format"]));
        var link = schemas["Linked"]!["properties"]!["link"]!["oneOf"]!.AsArray();
        Assert.Equal(["null", null], link.Select(option => (string?)option!["type"]));
        Assert.Equal("#/components/schemas/LinkId", (string?)link[1]!["$ref"]);
        Assert.Equal("#/components/schemas/LinkId", (string?)schemas["Linked"]!["properties"]!["id"]!["$ref"]);
    }

    // A member with a default value is described inline rather than through the id's component, and may be null or left out.
    [Fact]
    public async Task OpenApiDocument_DescribesAnOptionalNullableId_InlineAsNullOrAUuidString()
    {
        var document = await DocumentAsync();
        var linked = document["components"]!["schemas"]!["Linked"]!;

        var optional = linked["properties"]!["optional"]!;
        Assert.Equal(["null", "string"], optional["type"]!.AsArray().Select(type => (string?)type).Order(StringComparer.Ordinal));
        Assert.Equal("uuid", (string?)optional["format"]);
        Assert.DoesNotContain("optional", linked["required"]!.AsArray().Select(member => (string?)member));
    }

    [Fact]
    public async Task OpenApiDocument_DescribesCollectionsOfIds()
    {
        var document = await DocumentAsync();

        var bundle = document["components"]!["schemas"]!["Bundle"]!["properties"]!;
        foreach (var schema in (JsonNode[])[bundle["things"]!["items"]!, bundle["byName"]!["additionalProperties"]!])
        {
            Assert.Equal(("string", "uuid"), ((string?)schema["type"], (string?)schema["format"]));
        }

        var ids = document["paths"]!["/api/v1/things/many"]!["get"]!["parameters"]!.AsArray().Single(parameter => (string?)parameter!["name"] == "ids")!;
        Assert.Equal("array", (string?)ids["schema"]!["type"]);
        Assert.Equal(("string", "uuid"), ((string?)ids["schema"]!["items"]!["type"], (string?)ids["schema"]!["items"]!["format"]));
    }

    [Fact]
    public async Task OpenApiDocument_TypesIntegersAsIntegersOnly()
    {
        var document = await DocumentAsync();
        var schemas = document["components"]!["schemas"]!;

        Assert.Equal("integer", (string?)schemas["NewThing"]!["properties"]!["priority"]!["type"]);
        Assert.DoesNotContain("string", schemas["ProblemDetails"]!["properties"]!["status"]!["type"]!.AsArray().Select(type => (string?)type));
    }

    [Fact]
    public async Task OpenApiDocument_DescribesAJsonObject_AsAnObjectWithAnyMembers()
    {
        var document = await DocumentAsync();
        var schemas = document["components"]!["schemas"]!;

        Assert.Equal("#/components/schemas/JsonObject", (string?)schemas["Note"]!["properties"]!["data"]!["$ref"]);
        Assert.Equal("object", (string?)schemas["JsonObject"]!["type"]);
        Assert.Equal(new JsonObject(), schemas["JsonObject"]!["additionalProperties"], JsonNode.DeepEquals);
    }

    [Fact]
    public async Task OpenApiDocument_DescribesEveryProblemWithItsCode_AndValidationProblemsWithTheirErrors()
    {
        var document = await DocumentAsync();
        var schemas = document["components"]!["schemas"]!;

        foreach (var name in (string[])["ProblemDetails", "HttpValidationProblemDetails"])
        {
            Assert.Equal("string", (string?)schemas[name]!["properties"]!["code"]!["type"]);
            Assert.Contains("code", schemas[name]!["required"]!.AsArray().Select(member => (string?)member));
        }

        Assert.Equal("array", (string?)schemas["HttpValidationProblemDetails"]!["properties"]!["errors"]!["additionalProperties"]!["type"]);

        // The group declares the CSRF refusal (403) on each operation; an endpoint with a validator also declares its validation problem (400).
        Assert.Equal("#/components/schemas/ProblemDetails", (string?)Problem(document, "/api/v1/things/{id}", "get", "403"));
        Assert.Equal("#/components/schemas/ProblemDetails", (string?)Problem(document, "/api/v1/things", "post", "403"));
        Assert.Equal("#/components/schemas/HttpValidationProblemDetails", (string?)Problem(document, "/api/v1/things", "post", "400"));

        static JsonNode? Problem(JsonNode document, string path, string method, string status) =>
            document["paths"]![path]![method]!["responses"]![status]!["content"]!["application/problem+json"]!["schema"]!["$ref"];
    }

    [Fact]
    public async Task OpenApiDocument_DocumentsTheCsrfHeader_OnApiOperationsOnly()
    {
        var document = await DocumentAsync();

        var scheme = document["components"]!["securitySchemes"]!["csrf"]!;
        Assert.Equal(("apiKey", "header", "X-CSRF"), ((string?)scheme["type"], (string?)scheme["in"], (string?)scheme["name"]));
        foreach (var (path, method) in (ReadOnlySpan<(string, string)>)[("/api/v1/things/{id}", "get"), ("/api/v1/things", "get"), ("/api/v1/things", "post")])
        {
            Assert.Equal("""[{"csrf":[]}]""", document["paths"]![path]![method]!["security"]!.ToJsonString());
        }

        Assert.Null(document["paths"]!["/outside"]!["get"]!["security"]);
    }

    [Fact]
    public async Task OpenApiDocument_HasSgcsTitle_AndNoServer()
    {
        var document = await DocumentAsync();

        Assert.Equal(("SGC API", "v1"), ((string?)document["info"]!["title"], (string?)document["info"]!["version"]));
        Assert.Null(document["servers"]);
    }

    [Fact]
    public async Task Scalar_IsServedInDevelopment_FromTheHost_WithNothingSentToScalar()
    {
        await using var api = await StartAsync(environment: "Development");

        var response = await api.Client.GetAsync(new Uri("/scalar/v1", UriKind.Relative), Ct);

        Assert.Equal(StatusCodes.Status200OK, (int)response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        var page = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("<title>SGC API</title>", page, StringComparison.Ordinal);
        Assert.Contains("<script src=\"scalar.js\"></script>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("src=\"http", page, StringComparison.Ordinal);
        Assert.Contains("\"url\":\"openapi/v1.json\"", page, StringComparison.Ordinal);
        Assert.Contains("\"securitySchemes\":{\"csrf\":{\"value\":\"1\"}}", page, StringComparison.Ordinal);
        Assert.Contains("\"telemetry\":false", page, StringComparison.Ordinal);
        Assert.Contains("\"agent\":{\"disabled\":true}", page, StringComparison.Ordinal);
        Assert.Contains("\"mcp\":{\"disabled\":true}", page, StringComparison.Ordinal);

        var script = await api.Client.GetAsync(new Uri("/scalar/scalar.js", UriKind.Relative), Ct);
        Assert.Equal(StatusCodes.Status200OK, (int)script.StatusCode);
        Assert.Equal("text/javascript", script.Content.Headers.ContentType?.MediaType);
    }

    // Production never serves the API's description (owner decision, C6); a sandbox environment does, for integrations.
    [Theory]
    [InlineData("Production", StatusCodes.Status404NotFound, StatusCodes.Status404NotFound)]
    [InlineData("Staging", StatusCodes.Status200OK, StatusCodes.Status404NotFound)]
    [InlineData("Sandbox", StatusCodes.Status200OK, StatusCodes.Status404NotFound)]
    [InlineData("Development", StatusCodes.Status200OK, StatusCodes.Status200OK)]
    public async Task ApiDocumentation_IsServedOutsideProduction_AndScalarInDevelopmentOnly(string environment, int document, int scalar)
    {
        await using var api = await StartAsync(environment);

        Assert.Equal(document, (int)(await api.Client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(scalar, (int)(await api.Client.GetAsync(new Uri("/scalar/v1", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task TryWriteApiDocument_WritesTheServedDocument_WithoutStartingTheApp()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"sgc-openapi-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "v1.json");
        var started = new StartLog();
        await using var app = Build(services => services.AddSingleton(started).AddHostedService<RecordedStart>());
        Map(app);

        try
        {
            Assert.True(await app.TryWriteApiDocumentAsync([ApiExtensions.WriteDocumentArgument, path], Ct));

            Assert.False(started.Started);
            Assert.True(JsonNode.DeepEquals(await DocumentAsync(), JsonNode.Parse(await File.ReadAllTextAsync(path, Ct))));
            Assert.Equal(["v1.json"], Directory.GetFiles(directory).Select(Path.GetFileName));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task TryWriteApiDocument_RefusesEndpointsThatBreakTheApiRules_AndLeavesTheFileAsItWas()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"sgc-openapi-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "v1.json");
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(path, "previous", Ct);
        await using var app = Build();
        app.MapGet("/api/v1/loose", () => "no X-CSRF check");
        app.MapPost("/notes", (NewThing thing) => "its validator never runs");
        var tenants = app.MapApiGroup("tenants");
        tenants.MapGet("/{tenant}", (TenantId tenant) => "a tenant id from the route");
        tenants.MapPost("/", (TenantRequest request) => "a tenant id in the body");
        app.MapGet("/bff/gadgets", () => "a permission that no module registered").RequirePermission("gadgets.things.manage");

        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => app.TryWriteApiDocumentAsync([ApiExtensions.WriteDocumentArgument, path], Ct));

            Assert.Contains("/api/v1/loose is an /api endpoint outside MapApiGroup", error.Message, StringComparison.Ordinal);
            Assert.Contains("/notes has request validators that never run", error.Message, StringComparison.Ordinal);
            Assert.Contains("GET /api/v1/tenants/{tenant} reads a tenant id from the request", error.Message, StringComparison.Ordinal);
            Assert.Contains("POST /api/v1/tenants reads a tenant id from the request", error.Message, StringComparison.Ordinal);
            Assert.Contains("/bff/gadgets: gadgets.things.manage is not in the permission catalog", error.Message, StringComparison.Ordinal);
            Assert.Equal(["v1.json"], Directory.GetFiles(directory).Select(Path.GetFileName));
            Assert.Equal("previous", await File.ReadAllTextAsync(path, Ct));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData]
    [InlineData("--urls", "http://localhost:5000")]
    [InlineData(ApiExtensions.WriteDocumentArgument)]
    public async Task TryWriteApiDocument_DoesNothingWithoutItsArgumentAndAPath(params string[] args)
    {
        await using var app = WebApplication.CreateBuilder().Build();

        Assert.False(await app.TryWriteApiDocumentAsync(args, Ct));
    }

    [Fact]
    public async Task FindApiEndpointsWithoutCsrf_FindsTheApiEndpointsMappedOutsideAnApiGroup()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddApi();
        await using var app = builder.Build();
        app.MapApiGroup("things").MapGet("/", () => "in a group");
        app.MapGet("/api/v1/loose", () => "outside").WithDisplayName("Loose");
        app.MapGet("/bff/user", () => "not the API");

        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints);

        Assert.Equal(["Loose"], ApiExtensions.FindApiEndpointsWithoutCsrf(endpoints));
    }

    private static async Task<JsonNode> DocumentAsync()
    {
        await using var api = await StartAsync(environment: "Development");
        return JsonNode.Parse(await api.Client.GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative), Ct))!;
    }

    private static Task<HttpResponseMessage> SendAsync(TestApi api, HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path)
        {
            Content = body switch
            {
                null => null,
                HttpContent content => content,
                _ => JsonContent.Create(body),
            },
        };
        request.Headers.Add("X-CSRF", "1");
        return api.Client.SendAsync(request, Ct);
    }

    private static Task<TestApi> StartAsync(string environment = "Production", Action? onHandled = null) => TestApi.StartAsync(
        app => Map(app, onHandled),
        environment,
        services => services.AddApi().AddRequestValidators(typeof(ApiConventionsTests).Assembly));

    // An app that isn't started, as the Host is when its build writes the document.
    private static WebApplication Build(Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Logging.ClearProviders();
        builder.Services.AddErrorHandling().AddApi().AddRequestValidators(typeof(ApiConventionsTests).Assembly);
        configureServices?.Invoke(builder.Services);
        return builder.Build();
    }

    private static void Map(WebApplication app) => Map(app, onHandled: null);

    private static void Map(WebApplication app, Action? onHandled)
    {
        app.MapApiDocumentation();

        var things = app.MapApiGroup("things");
        things.MapGet("/{id}", (ThingId id) =>
        {
            onHandled?.Invoke();
            return TypedResults.Ok(new Thing(id, "Acme"));
        }).WithName("GetThing");
        things.MapGet("/", (ThingId? owner) => TypedResults.Ok(new Thing(owner ?? ThingId.New(), "Acme"))).WithName("FindThing");
        things.MapPost("/", (NewThing thing) =>
        {
            onHandled?.Invoke();
            return TypedResults.Ok(new Thing(thing.Owner, thing.Name!));
        }).WithName("AddThing").ProducesValidationProblem();
        things.MapGet("/many", (ThingId[] ids) => TypedResults.Ok(ids)).WithName("ListThings");
        things.MapPost("/bundle", (Bundle bundle) => TypedResults.Ok(bundle)).WithName("EchoBundle").ProducesValidationProblem();
        things.MapGet("/note", () => TypedResults.Ok(new Note([]))).WithName("GetNote");
        things.MapPost("/sized", (Sized sized) => TypedResults.Ok(sized)).WithName("EchoSized").ProducesValidationProblem();
        things.MapPost("/linked", (Linked linked) => TypedResults.Ok(linked)).WithName("EchoLinked").ProducesValidationProblem();
        things.MapPost("/scheduled", (Scheduled scheduled) => TypedResults.Ok(scheduled)).WithName("EchoScheduled").ProducesValidationProblem();
        things.MapPost("/graded", (Graded graded) => TypedResults.Ok(graded)).WithName("EchoGraded").ProducesValidationProblem();

        app.MapGet("/outside", () => "outside").WithName("Outside");
    }

    internal sealed record Thing(ThingId Id, string Name);

    internal sealed record NewThing(ThingId Owner, string? Name, int Priority = 0);

    internal sealed record Bundle(IReadOnlyList<ThingId> Things, Dictionary<string, ThingId> ByName, Dictionary<ThingId, string> Names);

    internal sealed record Note(JsonObject Data);

    internal sealed record Sized(ThingSize Size);

    // LinkId's first use is nullable. The last member may be left out.
    internal sealed record Linked(LinkId? Link, LinkId Id, LinkId? Optional = null);

    internal sealed record Scheduled(DateTimeOffset At, DateTimeOffset? Until = null);

    internal enum ThingSize
    {
        Small,
        ExtraLarge,
    }

    // ThingGrade's first use is nullable; ThingShade's only use is nullable, with a default value.
    internal sealed record Graded(ThingGrade? Grade, ThingGrade Other, ThingShade? Shade = null);

    internal enum ThingGrade
    {
        Low,
        High,
    }

    internal enum ThingShade
    {
        Light,
        Dark,
    }

    internal sealed record TenantRequest(TenantId Tenant);

    internal sealed class NewThingValidator : IRequestValidator<NewThing>
    {
        public void Validate(NewThing request, ValidationErrors errors) =>
            errors.Required(nameof(NewThing.Owner), request.Owner).Length(nameof(NewThing.Name), request.Name, 2, 80);
    }

    // The tests' own id type: a tenant id is never read from a request (ADR-0005).
    internal readonly record struct ThingId(Guid Value) : IStronglyTypedId<ThingId>
    {
        public static ThingId New() => new(Guid.CreateVersion7());

        public static ThingId From(Guid value) => new(value);

        public static ThingId Parse(string s, IFormatProvider? provider) => StronglyTypedId.Parse<ThingId>(s);

        public static bool TryParse(string? s, IFormatProvider? provider, out ThingId result) => StronglyTypedId.TryParse(s, out result);

        public override string ToString() => Value.ToString();
    }

    internal readonly record struct LinkId(Guid Value) : IStronglyTypedId<LinkId>
    {
        public static LinkId New() => new(Guid.CreateVersion7());

        public static LinkId From(Guid value) => new(value);

        public static LinkId Parse(string s, IFormatProvider? provider) => StronglyTypedId.Parse<LinkId>(s);

        public static bool TryParse(string? s, IFormatProvider? provider, out LinkId result) => StronglyTypedId.TryParse(s, out result);

        public override string ToString() => Value.ToString();
    }

    private sealed class StartLog
    {
        public bool Started { get; set; }
    }

    private sealed class RecordedStart(StartLog log) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            log.Started = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
