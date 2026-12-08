using Sgc.Modules.Audit;
using Sgc.Modules.Identity;
using Sgc.Modules.Tenancy;
using Sgc.ServiceDefaults;
using Sgc.Shared.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// First: the Host refuses to start unless it connects as sgc_app (ADR-0005), before Wolverine or the web server start.
builder.Services
    .AddAppRoleCheck()
    .AddErrorHandling()
    .AddApi()
    .AddSharedInfrastructure()
    .AddMessaging()
    .AddDatabaseHealthCheck()
    .AddTenancyModule(builder.Configuration)
    .AddIdentityModule(builder.Configuration)
    .AddAuditModule(builder.Configuration);

var app = builder.Build();

app.UseErrorHandling();

// ADR-0005: every request gets its tenant here, before authentication (task D2) and the endpoints.
// The health endpoints answer before this middleware runs, so liveness doesn't depend on the tenant directory.
app.UseTenantResolution();

app.MapDefaultEndpoints();
app.MapApiDocumentation();
app.MapTenancyEndpoints();
app.MapIdentityEndpoints();
app.MapAuditEndpoints();

// The build writes the OpenAPI document this way (Sgc.Host.csproj), without starting the app.
if (await app.TryWriteApiDocumentAsync(args))
{
    return;
}

app.Run();
