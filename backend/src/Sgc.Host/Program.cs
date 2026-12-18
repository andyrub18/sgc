using Sgc.Modules.Access;
using Sgc.Modules.Audit;
using Sgc.Modules.Identity;
using Sgc.Modules.Organization;
using Sgc.Modules.Tenancy;
using Sgc.ServiceDefaults;
using Sgc.Shared.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Infrastructure.Time;

// The image's health check (I6): another process of the same assembly asks the running Host whether it's live, then exits.
if (HealthCheckCommand.IsRequested(args))
{
    Environment.ExitCode = await HealthCheckCommand.RunAsync();
    return;
}

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// First: the Host refuses to start unless it connects as sgc_app (ADR-0005), before Wolverine or the web server start,
// and unless it can read the time zones that requests name (Phase 1 task B8).
builder.Services
    .AddAppRoleCheck()
    .AddTimeZoneDataCheck()
    .AddErrorHandling()
    .AddApi()
    .AddSharedInfrastructure()
    .AddMessaging()
    .AddDatabaseHealthCheck()

    // The modules, after messaging. In Development, their seeders of the development tenant run in this order once Wolverine has started,
    // so each may use the data of the modules above it (Phase 1 task A2). Organization asks Identity, and Access asks both (C4, C5):
    // Access's seeder gives Tenant Admin to a user that Identity's seeded (C7).
    .AddTenancyModule(builder.Configuration)
    .AddIdentityModule(builder.Configuration)
    .AddOrganizationModule(builder.Configuration)
    .AddAccessModule(builder.Configuration)
    .AddAuditModule(builder.Configuration);

var app = builder.Build();

app.UseErrorHandling();

// ADR-0005: every request gets its tenant here, before authentication and the endpoints.
// The health endpoints answer before this middleware runs, so liveness doesn't depend on the tenant directory.
app.UseTenantResolution();

// ADR-0006: explicit calls, after the tenant, so that the OpenID Connect callback (/signin-oidc) already has it.
// Without them, WebApplication would add both first in the pipeline.
app.UseAuthentication();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapApiDocumentation();
app.MapTenancyEndpoints();
app.MapIdentityEndpoints();
app.MapOrganizationEndpoints();
app.MapAccessEndpoints();
app.MapAuditEndpoints();

// The SPA, which the image's build puts in wwwroot (ADR-0012). Last: a page that no endpoint matched gets index.html.
app.UseWebApp();

// The build writes the OpenAPI document this way (Sgc.Host.csproj), without starting the app.
if (await app.TryWriteApiDocumentAsync(args))
{
    return;
}

app.Run();
