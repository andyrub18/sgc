using Sgc.MigrationService;
using Sgc.Modules.Access;
using Sgc.Modules.Audit;
using Sgc.Modules.Identity;
using Sgc.Modules.Organization;
using Sgc.Modules.Tenancy;
using Sgc.ServiceDefaults;
using Sgc.Shared.Infrastructure;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();

// The same modules as the Host, but only their persistence: their DbContexts, whose migrations run here, and their development seeders.
// Never messaging, hosted services or anything else of the Host's: this process runs as sgc_migrator, which bypasses row-level security.
// Architecture tests check all three.
builder.Services
    .AddSharedInfrastructure()
    .AddTenancyPersistence(builder.Configuration)
    .AddIdentityPersistence(builder.Configuration)
    .AddOrganizationPersistence(builder.Configuration)
    .AddAccessPersistence(builder.Configuration)
    .AddAuditPersistence(builder.Configuration)
    .AddHostedService<MigrationWorker>();

builder.Build().Run();
