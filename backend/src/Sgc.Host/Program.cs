using Sgc.Modules.Audit;
using Sgc.Modules.Identity;
using Sgc.Modules.Tenancy;
using Sgc.ServiceDefaults;
using Sgc.Shared.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services
    .AddErrorHandling()
    .AddSharedInfrastructure()
    .AddMessaging()
    .AddTenancyModule(builder.Configuration)
    .AddIdentityModule(builder.Configuration)
    .AddAuditModule(builder.Configuration);

var app = builder.Build();

app.UseErrorHandling();
app.MapDefaultEndpoints();
app.MapTenancyEndpoints();
app.MapIdentityEndpoints();
app.MapAuditEndpoints();

app.Run();
