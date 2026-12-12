# ADR-0029: The solution file at the repository root

- **Status:** Accepted
- **Date:** 2026-12-12
- **Deciders:** Project owner
- **Related:** [ADR-0003](0003-monorepo-and-rewrite-strategy.md) (amended: repository layout),
  [ADR-0017](0017-dotnet-sdk-pin-and-tools-at-repository-root.md) (amended: `backend/` no longer keeps `Sgc.slnx`)

## Context

- ADR-0003's layout puts the .NET solution, `Sgc.slnx`, in `backend/`. ADR-0017 moved `global.json` and the tool manifest to the root,
  because the .NET CLI looks for them in the working directory and its parents. It left `Sgc.slnx` in `backend/` without weighing its place.
- The documented commands run from the repository root, so each one names the solution: `dotnet build backend/Sgc.slnx`.
  At the root, `dotnet build` alone finds no solution.
- The project owner works in VS Code opened at the root, and asked for the solution there (2026-12-12). A tool that looks for a solution
  in the folder it opens then finds it with no setting, and the solution can show the root's files: the Dockerfile, the CI workflow, the README, `global.json`.
- Checked on the development machine on 2026-12-12, before the move:
  - The C# extension (11.10.7) found `backend/Sgc.slnx` by itself and loaded the 18 projects. The language server didn't need the move.
  - C# Dev Kit (11.12.10) showed no solution, for another reason: a user setting turns it off. Where the solution is doesn't change that.
- The move is cheap now and dearer later: 24 lines in 9 files name the solution's path, and Phase 1 adds two modules and their projects.

## Decision

**`Sgc.slnx` lives at the repository root. The projects, `Directory.Build.props` and `Directory.Packages.props` stay in `backend/`.**

- The solution lists each project by its path under `backend/`. Its solution folders keep their names (`/src/`, `/src/Modules/<Name>/`, `/src/Shared/`, `/tests/`),
  so the tree an editor shows is the same.
- A `Solution Items` folder lists the files that shape the build and sit outside the projects: `global.json`, `.config/dotnet-tools.json`, `.editorconfig`,
  `backend/Directory.Build.props`, `backend/Directory.Packages.props`, the `Dockerfile` and `.dockerignore`, `.github/workflows/ci.yml`,
  `.gitattributes`, `.gitignore`, `README.md`, `CLAUDE.md` and `LICENSE`.
- From the root, `dotnet build`, `dotnet test` and `dotnet format` need no argument. CI names `Sgc.slnx`, so a project file added at the root one day
  can't change what CI builds.
- `Directory.*.props` stay in `backend/`. MSBuild finds them by walking up from each project (ADR-0017), the Dockerfile copies them from there,
  and at the root they would apply to any project outside `backend/`.
- The image's build publishes projects and doesn't read the solution, so `.dockerignore` keeps `Sgc.slnx` out.
- Code that looks for the `backend/` folder finds it by `Directory.Packages.props`, which only that folder holds, not by the solution.
- CI's change detection counts `Sgc.slnx` as a backend file and an exit-demo file.
- `.vscode/settings.json` names the solution (`dotnet.defaultSolution`), so the C# extension and C# Dev Kit open it without asking if a second solution ever exists.

## Consequences

### Positive

- The everyday commands lose their path: `dotnet build`, `dotnet test`, `dotnet format`. Measured after the move: the three run from the root with no argument.
- A tool or an editor opened at the root finds the solution in the first place it looks.
- The files that decide how the build behaves show next to the projects.

### Negative / costs

- One more .NET file at a root that also hosts web tooling (ADR-0003 already names mixed tooling as a cost).
- `backend/` alone no longer opens as a solution: an editor opened on that folder finds none.
- A new project is added with its `backend/…` path, and a new root file joins `Solution Items` by hand.
- Git records a new file, not a rename, because every project line changed. The earlier history is under the old path (`git log -- backend/Sgc.slnx`).

### Follow-ups

- [x] ADR-0003 and ADR-0017 status lines: amended by this ADR.
- [x] `CLAUDE.md`, the README, the `/new-module` and `/add-feature` skills, `.vscode/tasks.json`, CI and the license script's message name the new place.
- [x] The two tests that looked for `Sgc.slnx` to find `backend/` look for `Directory.Packages.props`.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Keep `backend/Sgc.slnx` and only set `dotnet.defaultSolution` in `.vscode/settings.json` | It helps VS Code alone. Every command still names the path, and the root's files stay outside the solution |
| Move the solution and `Directory.*.props` | MSBuild finds the props files either way. Moving them changes the Dockerfile and `.dockerignore` for no gain, and makes them apply to the whole repository |
| Move everything up: `src/` and `tests/` at the root | It undoes ADR-0003's split between `backend/` and `web/`, and touches every path in CI, the Dockerfile, the hooks and the docs |
| A second solution at the root beside `backend/Sgc.slnx` | Two lists of projects to keep the same. A project added to one only builds in some tools |
