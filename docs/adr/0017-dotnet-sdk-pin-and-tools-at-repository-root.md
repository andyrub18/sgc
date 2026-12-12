# ADR-0017: .NET SDK pin and tool manifest at the repository root

- **Status:** Accepted, amended by [ADR-0029](0029-solution-file-at-the-repository-root.md) (`Sgc.slnx` moves to the root too)
- **Date:** 2026-12-06
- **Deciders:** Project owner
- **Related:** [ADR-0002](0002-modular-monolith-dotnet.md) (targets .NET 10, pinned with `global.json`),
  [ADR-0003](0003-monorepo-and-rewrite-strategy.md) (amended: repository layout), [Phase 0](../phases/00-foundations.md) tasks B1 and B4

## Context

- ADR-0002 targets .NET 10 and pins the SDK with `global.json`. ADR-0003's layout puts `global.json` and `.config/dotnet-tools.json` in `backend/`.
- The .NET CLI looks for both files in the **current working directory and its parents**, not next to the project or solution being built.
- The documented commands (`CLAUDE.md`, README, CI) run from the repository root: `dotnet build backend/Sgc.slnx`,
  `dotnet run --project backend/src/Sgc.AppHost`, `dotnet ef migrations add … --project backend/src/Modules/…`.
- The development machine has SDKs 10.0.404 and 11.0.100. Measured on 2026-12-06:

  | Files in | Command run from | Result |
  | --- | --- | --- |
  | `backend/` | repository root | SDK **11.0.100**; `dotnet tool restore`: "Cannot find a manifest file" |
  | `backend/` | `backend/` | SDK 10.0.404; manifest found |
  | repository root | repository root | SDK 10.0.404 |
  | repository root | `backend/` | SDK 10.0.404 |

- A silent SDK switch isn't harmless. The build sets `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`,
  so a newer SDK brings new analyzer warnings, and the same commit can pass on one machine and fail on another.

## Decision

**`global.json` and `.config/dotnet-tools.json` live at the repository root.** Everything else ADR-0003 places in `backend/` stays there.

- `/global.json` pins SDK `10.0.100` with `rollForward: latestFeature`: the newest installed 10.0 SDK, never 11.
- `/.config/dotnet-tools.json` holds the local tools (`dotnet-ef`, pinned). `dotnet tool restore` works from the root and from any subfolder.
- `backend/` keeps `Sgc.slnx`, `Directory.Build.props` and `Directory.Packages.props`.
  MSBuild finds `Directory.*.props` by walking up from each project, so their location works wherever the command runs.
- CI installs the SDK from the same file (`actions/setup-dotnet` with `global-json-file: global.json`).
- Moving to .NET 12 (ADR-0002) means changing this one root file.

## Consequences

### Positive

- The same SDK and tools whether a command runs from the root, from `backend/`, or from an editor opened at the root.
- The commands in `CLAUDE.md` and the README work as written.

### Negative / costs

- Two more .NET files at a root that also hosts web tooling (mixed tooling is already a known cost in ADR-0003).
- The pin applies to any .NET code anywhere in the repository. None is planned outside `backend/`.

### Follow-ups

- [x] ADR-0003 status line: amended by this ADR.
- [x] Phase 0 spec: B1, B4 and the target layout point to the root files.
- [ ] CI (Phase 0 I-tasks): `setup-dotnet` reads `global-json-file: global.json`.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Keep both files in `backend/` and run every `dotnet` command from there | Easy to forget. A command run from the root silently builds with SDK 11 and can't find `dotnet-ef` |
| Root files, explained only in the Phase 0 spec | ADR-0003 would still say `backend/`. Agents treat accepted ADRs as binding, so one could move the files back |
| A `global.json` in both the root and `backend/` | Two pins to keep in sync. When they drift, the original problem returns |
