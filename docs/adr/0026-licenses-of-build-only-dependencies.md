# ADR-0026: Licenses of build-only dependencies

- **Status:** Accepted
- **Date:** 2026-12-12
- **Deciders:** Project owner
- **Related:** [ADR-0015](0015-dependency-licensing-policy.md) (amended: the *CI license gate* line in its Hygiene), [ADR-0016](0016-project-license-and-open-core.md),
  [Phase 0](../phases/00-foundations.md) task I7

## Context

- **ADR-0015's allowed list** is headed "libraries linked into our code". Its CI license gate says: "generate NuGet and npm license reports and fail on anything
  outside the allowed list unless it's explicitly waived in `deploy/license-waivers.json` with an ADR reference."
  It doesn't say whether the list applies to packages that never ship.
- **What ships, and what doesn't:**
  - The browser downloads the bundle that Vite builds from the npm production dependencies. The `sgc` and `sgc-migrations` images (I6) hold the published
    `Sgc.Host` and `Sgc.MigrationService`, with their NuGet packages.
  - The rest only builds or tests SGC: npm's development dependencies (Vite, Vitest, Biome, Tailwind's compiler, `openapi-typescript`, jsdom…),
    the test projects' packages, the AppHost's (Aspire), and packages that a library keeps private, such as EF Core Design for `dotnet ef`.
- **Counted on 2026-12-12 from the lock files:**
  - npm: 305 packages. The 29 that ship are MIT, except `lucide-react` (ISC) and `isbot` (Unlicense), all on ADR-0015's list.
    Six build-only packages are outside it: `@csstools/color-helpers` and `@csstools/css-syntax-patches-for-csstree` (MIT-0, through jsdom),
    `mdn-data` (CC0-1.0, through Tailwind's compiler), `caniuse-lite` (CC-BY-4.0: the browser support data that `browserslist` reads while building),
    `lru-cache` 11 (BlueOak-1.0.0, through jsdom) and `argparse` (Python-2.0, through `openapi-typescript`).
    Two more, `@inlang/plugin-message-format` and `sqlite-wasm-kysely`, have no license field; their LICENSE files are MIT.
  - NuGet: 238 packages, all MIT, Apache-2.0, BSD-3-Clause or PostgreSQL, except `Fractions` 7.3.0, which declares only a license file (BSD-2-Clause)
    and comes through the AppHost.
- **What these licenses ask:** MIT-0 and CC0-1.0 ask nothing. BlueOak-1.0.0, Python-2.0 and CC-BY-4.0 ask for the notice or attribution when the work is
  passed on. A build-only package is never passed on: it's in neither the bundle nor the images. CC-BY-4.0 isn't a software license, but `caniuse-lite` is data.
- **What ADR-0015 guards against applies to tools too:** commercial terms, revenue thresholds and source-available restrictions govern *using* a package,
  not only shipping it. A test library under a commercial license (FluentAssertions 8, on ADR-0015's avoid list) costs money even though it never ships.
- **Without a rule,** each of the six needs a waiver citing an ADR, and no ADR allows them. `caniuse-lite` publishes a new version every few weeks.

## Decision

**A package that never ships may also use MIT-0, CC0-1.0, BlueOak-1.0.0, Python-2.0 or CC-BY-4.0 (for data). The license gate checks shipped packages
against ADR-0015's list alone, and build-only packages against both lists.**

### Shipped and build-only

| Ecosystem | Shipped | Build-only |
| --- | --- | --- |
| npm | Every package in `web/package-lock.json` not marked `dev`: the production dependencies and theirs | The packages marked `dev` |
| NuGet | Every package in the lock files of the projects the `Dockerfile` publishes: `Sgc.Host` and `Sgc.MigrationService` | Packages found only in other lock files: the tests, the AppHost, and libraries' private packages |

A package in both is shipped. When a project joins an image, or a package moves to the production dependencies, the gate holds it to ADR-0015's list.

### The build-only list

| License | What it asks | Seen in |
| --- | --- | --- |
| MIT-0 | Nothing (MIT without its notice condition) | `@csstools/*` |
| CC0-1.0 | Nothing (a public domain dedication) | `mdn-data` |
| BlueOak-1.0.0 | Its notice, to whoever gets a copy | `lru-cache` |
| Python-2.0 | Its notice, in copies | `argparse` |
| CC-BY-4.0 | Attribution, when the work is shared. For data only, never code | `caniuse-lite` |

### Unchanged

- GPL or AGPL, source-available, commercial or license-key-gated packages still need a `Proposed` ADR first, build-only or not (ADR-0015).
  So does ADR-0015's avoid list, which names test packages.
- Another license for a build-only package needs a waiver in `deploy/license-waivers.json`. It may cite this ADR if the license is permissive in the same way:
  no fee, no limit on use, and conditions only when passing the package on.

### Waivers

- A waiver names the package and the license it declares, not the version. An update that keeps the license passes, and one that changes it fails,
  as ADR-0015's "a license change in an update blocks the merge" asks.
- A package that declares no license expression (no license field, a license file only, or a text that isn't an SPDX expression) is waived by version,
  with the license read from its file. Each new version needs a new reading.
- A waiver that no package uses fails the gate, so the file holds only what's needed.

## Consequences

### Positive

- The gate passes on today's packages with three waivers, all for missing metadata. New versions of `caniuse-lite` or `mdn-data` need nothing.
- What ships is held to ADR-0015's list, unchanged.
- The same split tells the third-party notices file what to list: only shipped packages (see Follow-ups).

### Negative / costs

- Two lists instead of one, and the split depends on how a package is declared.
  - npm's `dev` flag says where a package is declared, not what Vite bundles. A development dependency that application code imports without a guard
    would reach the browser while the gate treats it as build-only. The devtools reach `src/` today, behind `import.meta.env.DEV`, which a production build
    removes. The licenses on this list are permissive, so the worst case is a missing notice.
  - A new image project has to be added to the gate's list of published projects. A test compares that list with the `Dockerfile`'s `dotnet publish` lines.
- A waiver for a package without a license expression needs a new reading at every version of that package.

### Follow-ups

- The images' third-party notices ([Phase 0 Follow-ups](../phases/00-foundations.md#8-follow-ups), publishing the images) can come from the gate's shipped packages.

## Alternatives considered

| Option | Why not |
| --- | --- |
| One list for every package, with a waiver for each build-only exception citing ADR-0015 | ADR-0015 doesn't allow these licenses, so the reference authorizes nothing. Six waivers today, and one more for each new MIT-0 or CC0 tool |
| Check only shipped packages | Tools carry ADR-0015's real risks too: commercial and source-available terms govern using a package, not only shipping it |
| Add the five licenses to ADR-0015's list for every package | CC-BY-4.0 isn't meant for code, and none of them was reviewed for code that ships. What ships stays on the list ADR-0015 reviewed |
