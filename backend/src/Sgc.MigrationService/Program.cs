using Sgc.MigrationService;
using Sgc.ServiceDefaults;
using Sgc.Shared.Infrastructure;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.Services
    .AddSharedInfrastructure()
    .AddHostedService<MigrationWorker>();

builder.Build().Run();
