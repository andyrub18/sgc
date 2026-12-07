var builder = DistributedApplication.CreateBuilder(args);

// Postgres, Keycloak, Mailpit and the web app join in task H1. Paths are relative to this project.
var migrations = builder.AddDotnetProject("migrations", "../Sgc.MigrationService/Sgc.MigrationService.csproj");

builder.AddDotnetProject("host", "../Sgc.Host/Sgc.Host.csproj")
    .WaitForCompletion(migrations);

builder.Build().Run();
