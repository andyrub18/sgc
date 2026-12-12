---
name: new-module
description: Scaffold a new backend module (bounded context) under backend/src/Modules following ADR-0002 — implementation and Contracts projects, internal DbContext with its own schema, RLS-ready initial migration, DI and endpoint registration in the Host and MigrationService, a test project, and solution entries. Use when a phase introduces a module that does not exist yet.
argument-hint: <ModuleName>
---

# Scaffold module `$ARGUMENTS`

Below, `<Module>` is the module name given (**$ARGUMENTS**, PascalCase) and `<module>` its lowercase form.

## Preconditions

- The module must appear in the module table of `docs/adr/0002-modular-monolith-dotnet.md`.
  If it doesn't, **stop** and propose an ADR (`/adr`) first.
- Look at an existing module (e.g. `Tenancy`) and copy its conventions exactly. Consistency beats novelty.

## Create

1. Projects (add both to `Sgc.slnx`, at the repository root, in a `/src/Modules/<Module>/` solution folder):
   - `backend/src/Modules/<Module>/Sgc.Modules.<Module>/` references `Sgc.Shared.Kernel`, `Sgc.Shared.Infrastructure`, and other modules' `*.Contracts` **only** if needed.
   - `backend/src/Modules/<Module>/Sgc.Modules.<Module>.Contracts/` references `Sgc.Shared.Kernel` only.
2. Folders: `Domain/`, `Features/`, `Infrastructure/` (with `Migrations/`), plus `Contracts/Events/`, `Contracts/Queries/`.
3. `Contracts/Permissions.cs`: permission constants `"<module>.<resource>.<action>"` (lowercase module name), registered in the permission catalog.
   `Domain/<Module>Errors.cs`: `internal static class <Module>Errors`, the module's list of errors (`static readonly Error` fields, and `const string` validation codes),
   with codes starting `<module>.` (see `backend.md`, Domain). It starts empty.
4. `Infrastructure/<Module>DbContext.cs`:
   - `internal sealed class <Module>DbContext(DbContextOptions<<Module>DbContext> options, ITenantContext tenantContext) : ModuleDbContext(options, Schema, tenantContext)`
     with `internal const string Schema = "<module>";` (lowercase letters, digits and underscores);
   - `ModuleDbContext` applies the schema, the assembly's `IEntityTypeConfiguration<T>` classes, strongly-typed id converters (module, Contracts and Kernel),
     `timestamptz`, application-generated keys, and the `"tenant"` query filter on `ITenantOwned` entities. Anything else goes in `ConfigureModel`;
   - every entity declares its tenancy, or building the model fails: `ITenantOwned` (aggregate children included), or `.IsGlobal()` in `ConfigureModel` for a global table.
     No implicit many-to-many (map the join as an `ITenantOwned` entity), and `OwnsMany` is stored with `.ToJson()`;
   - registered with `services.AddModuleDbContext<<Module>DbContext>(configuration, <Module>DbContext.Schema)`:
     snake_case names, the migrations history table inside the module schema, the tenant interceptors (stamping on save, `app.tenant_id` on each connection)
     and the outbox interceptor (an aggregate's raised integration events are stored on `SaveChangesAsync`);
   - `Infrastructure/<Module>DesignTimeDbContextFactory.cs`: an `internal sealed` `IDesignTimeDbContextFactory<<Module>DbContext>` returning
     `new(new DbContextOptionsBuilder<<Module>DbContext>().UseModulePostgres("Host=design-time", <Module>DbContext.Schema).Options, new TenantContext())`,
     and a `Microsoft.EntityFrameworkCore.Design` reference with `PrivateAssets="all"`, so that `dotnet ef migrations add` works.
     Next to it, `<PrunePackageReference Remove="Microsoft.EntityFrameworkCore.Design" />`: `Directory.Build.props` prunes the package from every
     other project (I6), and a direct reference to a pruned package fails the restore (NU1510);
5. `<Module>Module.cs`, the only public implementation type besides message handler adapters (ADR-0019):
   - `Add<Module>Persistence(this IServiceCollection, IConfiguration)` registers the DbContext and the development seeders, and nothing else:
     it's all the migration service calls;
   - `Add<Module>Module(this IServiceCollection, IConfiguration)` calls `Add<Module>Persistence`, then registers handlers,
     request validators (`AddRequestValidators(typeof(<Module>Module).Assembly)`) and its message handler adapters (`AddMessageHandlers(typeof(<Module>Module).Assembly)`),
     even before the module has one;
   - `Map<Module>Endpoints(this IEndpointRouteBuilder)` maps its groups with `endpoints.MapApiGroup("<resource>")` (`/api/v1/<resource>`, which adds the CSRF filter,
     then request validation), and the default authorization requirement.
6. Register the module in `Sgc.Host` (`Add<Module>Module` and `Map<Module>Endpoints`) and in `Sgc.MigrationService` (`Add<Module>Persistence` only:
   it applies the context's migrations as `sgc_migrator`, and default privileges give `sgc_app` its rights). Architecture tests check both.
   Development data goes in an `IDevelopmentSeeder` registered in `Add<Module>Persistence` with `services.AddDevelopmentSeeder<T>()` (see `backend.md`, Migrations).
7. Tests: `backend/tests/Sgc.Modules.<Module>.Tests/` for domain unit tests, created together with its first test
   (Microsoft Testing Platform fails a test project that runs no tests). Add integration tests in `Sgc.IntegrationTests` once the module has
   a migration, a seeder or an endpoint: reference the module from it, and give both test projects `InternalsVisibleTo` in the module's project file.
8. Initial migration: create the schema. Every tenant-owned table calls `EnableTenantRls`.

## Verify

- `dotnet build`, from the repository root, with zero warnings.
- `dotnet test`: the architecture tests must pick up the new module automatically. They find modules through `Sgc.Host`'s references,
  and `EveryModuleFolder_IsRegisteredInTheHost` and `EveryModule_IsRegisteredInTheMigrationService` fail until step 6 is done. If discovery misses a registered module, fix the discovery, not the rule.
  The RLS coverage test must pass.
- Report: the files created, where the module is registered, and the commands you ran with their results.
