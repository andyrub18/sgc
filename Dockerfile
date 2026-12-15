# SGC's container images (Phase 0, task I6). One Dockerfile, two images:
#
#   docker build --target sgc-migrations -t sgc-migrations .   applies the migrations as sgc_migrator, then exits
#   docker build -t sgc .                                      the Host: API, BFF and the SPA on port 8080, as sgc_app
#
# Base images are pinned by version and digest: update the two together. The build stages run on the builder's platform:
# their output (the SPA, framework-dependent .NET assemblies without native code) runs on any platform the runtime image has.

# --- The SPA (ADR-0012) --------------------------------------------------------------------------------------------------------------------
FROM --platform=$BUILDPLATFORM node:24.24.0-bookworm-slim@sha256:115c0283a4266dd3efe6c0cd3841738842d8fd66fb8b4fd2eebbaee2ff7d27b8 AS web
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
# No install scripts: no package the build uses has one (fsevents, macOS only, isn't installed here).
RUN --mount=type=cache,id=sgc-npm,target=/root/.npm npm ci --ignore-scripts --no-audit --no-fund
COPY web/ ./
# dist/.vite/manifest.json is only for `npm run size` (G2): not served.
RUN npm run build && rm -rf dist/.vite

# --- The backend --------------------------------------------------------------------------------------------------------------------------
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0.405-noble@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS backend
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1
WORKDIR /src
# The SDK pin, and the analyzers' settings: the build treats their warnings as errors, as in CI.
COPY global.json .editorconfig ./
COPY backend/Directory.Build.props backend/Directory.Packages.props backend/
COPY backend/src/ backend/src/
# In wwwroot before the publish, which lists each file, compresses it and computes its ETag for MapStaticAssets (ADR-0025).
COPY --from=web /src/web/dist/ backend/src/Sgc.Host/wwwroot/
# Exactly the packages of the committed lock files (ADR-0015). The restore and the publish share one step, since the packages live only in the cache,
# which BuildKit may empty between builds. Framework-dependent, without the native launcher: the image starts the assemblies with `dotnet`.
RUN --mount=type=cache,id=sgc-nuget,target=/root/.nuget/packages \
    dotnet restore backend/src/Sgc.Host --locked-mode \
    && dotnet restore backend/src/Sgc.MigrationService --locked-mode \
    && dotnet publish backend/src/Sgc.Host -c Release --no-restore -p:UseAppHost=false -o /app/host \
    && dotnet publish backend/src/Sgc.MigrationService -c Release --no-restore -p:UseAppHost=false -o /app/migrations

# --- Runtime --------------------------------------------------------------------------------------------------------------------------------
# Ubuntu chiseled: the .NET runtime and ASP.NET Core with only the libraries they need. No shell, no package manager, and a non-root user, app (1654).
# The -extra variant adds the time zones' data, which the Host needs to read the zone a request names (Phase 1 task B8), and ICU.
# .NET still runs with invariant globalization, as on the plain variant, which sets it: the backend formats with the invariant culture
# and stores instants in UTC, and the browser formats for each language. A feature that needs a language's formats on the server turns it off.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled-extra@sha256:ec3eec864c197dc642d95cb0c5439cf4c8b8b2d12a1de3d93438580f3dace63e AS runtime
LABEL org.opencontainers.image.title="SGC" \
      org.opencontainers.image.licenses="AGPL-3.0-only"
# No Kerberos library either: without this, Npgsql's offer of GSS encryption logs an error at the first connection. A connection string may still set it.
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true \
    PGGSSENCMODE=disable
WORKDIR /app
# SGC's license (ADR-0016), which goes with the code it covers.
COPY LICENSE ./
USER $APP_UID

# Run once per release, before the Host: it exits when every module is migrated. Seeds development data in Development only.
FROM runtime AS sgc-migrations
COPY --from=backend /app/migrations/ ./
ENTRYPOINT ["dotnet", "Sgc.MigrationService.dll"]

# Last, so that it's the default target. The files belong to root: the app reads them and can't change them.
FROM runtime AS sgc
COPY --from=backend /app/host/ ./
EXPOSE 8080
# The Host asks its own /health/live: the image has no curl. Checked every 2 seconds while it starts, then every 30.
# It asks http://127.0.0.1 on the first port of ASPNETCORE_HTTP_PORTS: change the port with that variable, and keep 127.0.0.1 in a restricted AllowedHosts.
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --start-interval=2s --retries=3 \
    CMD ["dotnet", "Sgc.Host.dll", "--health-check"]
ENTRYPOINT ["dotnet", "Sgc.Host.dll"]
