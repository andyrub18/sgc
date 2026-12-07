using Sgc.Modules.Audit;
using Sgc.Modules.Identity;
using Sgc.Modules.Tenancy;
using Sgc.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services
    .AddTenancyModule(builder.Configuration)
    .AddIdentityModule(builder.Configuration)
    .AddAuditModule(builder.Configuration);

var app = builder.Build();

app.MapDefaultEndpoints();
app.MapTenancyEndpoints();
app.MapIdentityEndpoints();
app.MapAuditEndpoints();

app.Run();
