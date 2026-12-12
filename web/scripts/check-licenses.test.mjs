import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import {
	check,
	npmPackages,
	nugetPackages,
	nuspecLicense,
	parseWaivers,
	publishedProjects,
	report,
	satisfies,
} from "./check-licenses.mjs";

const root = path.resolve(
	path.dirname(fileURLToPath(import.meta.url)),
	"../..",
);
const lower = (ids) => new Set(ids.map((id) => id.toLowerCase()));

describe("satisfies", () => {
	const allowed = lower(["MIT", "Apache-2.0", "LGPL-2.1-only"]);

	it.each([
		["MIT", true],
		["mit", true],
		["GPL-3.0-only", false],
		["MIT OR GPL-3.0-only", true],
		["GPL-3.0-only OR MIT", true],
		["GPL-3.0-only OR SSPL-1.0", false],
		["MIT AND Apache-2.0", true],
		["MIT AND GPL-3.0-only", false],
		["GPL-3.0-only AND MIT", false],
		// AND binds tighter than OR.
		["MIT OR GPL-3.0-only AND Apache-2.0", true],
		["GPL-3.0-only OR MIT AND SSPL-1.0", false],
		["(MIT OR GPL-3.0-only) AND Apache-2.0", true],
		["(MIT OR GPL-3.0-only) AND SSPL-1.0", false],
		["((MIT))", true],
		["(MIT OR CC0-1.0)", true],
		["mit or apache-2.0", true],
		["Apache-2.0 WITH LLVM-exception", true],
		["GPL-2.0-only WITH Classpath-exception-2.0", false],
		["LGPL-2.1-only+", true],
		["LicenseRef-Proprietary", false],
		["UNLICENSED", false],
	])("%s → %s", (expression, expected) => {
		expect(satisfies(expression, allowed)).toBe(expected);
	});

	it.each([
		"",
		"SEE LICENSE IN LICENSE.md",
		"MIT OR",
		"OR MIT",
		"MIT AND",
		"(MIT",
		"(MIT Apache-2.0",
		"MIT)",
		"MIT Apache-2.0",
		"MIT WITH",
		"MIT WITH OR",
		"()",
		"https://example.com/license",
	])("%j isn't an expression", (expression) => {
		expect(satisfies(expression, allowed)).toBeUndefined();
	});
});

describe("npmPackages", () => {
	const lock = {
		lockfileVersion: 3,
		packages: {
			"": { name: "sgc" },
			"node_modules/react": { version: "19.2.6", license: "MIT" },
			"node_modules/@scope/tool": {
				version: "1.0.0",
				license: "ISC",
				dev: true,
			},
			"node_modules/jsdom/node_modules/lru-cache": {
				version: "11.3.6",
				license: "BlueOak-1.0.0",
				dev: true,
			},
			"node_modules/no-field": { version: "0.3.0", dev: true },
			"node_modules/alias": {
				name: "real-name",
				version: "2.0.0",
				license: "MIT",
			},
			"node_modules/local": { resolved: "../local", link: true },
		},
	};

	it("reads each package's name, version and license, and whether it ships", () => {
		expect(npmPackages(lock)).toEqual([
			{ name: "react", version: "19.2.6", license: "MIT", shipped: true },
			{ name: "@scope/tool", version: "1.0.0", license: "ISC", shipped: false },
			{
				name: "lru-cache",
				version: "11.3.6",
				license: "BlueOak-1.0.0",
				shipped: false,
			},
			{
				name: "no-field",
				version: "0.3.0",
				license: null,
				detail: "no license field",
				shipped: false,
			},
			{ name: "real-name", version: "2.0.0", license: "MIT", shipped: true },
		]);
	});

	it("keeps one copy of a package, which ships if any copy does", () => {
		const packages = npmPackages({
			lockfileVersion: 3,
			packages: {
				"node_modules/a/node_modules/shared": {
					version: "1.0.0",
					license: "MIT",
					dev: true,
				},
				"node_modules/shared": { version: "1.0.0", license: "MIT" },
				"node_modules/b/node_modules/shared": {
					version: "2.0.0",
					license: "MIT",
					dev: true,
				},
			},
		});
		expect(packages).toEqual([
			{ name: "shared", version: "1.0.0", license: "MIT", shipped: true },
			{ name: "shared", version: "2.0.0", license: "MIT", shipped: false },
		]);
	});

	it("refuses a lockfile without licenses", () => {
		expect(() => npmPackages({ lockfileVersion: 1, packages: {} })).toThrow(
			/version 2/,
		);
	});
});

describe("nuspecLicense", () => {
	it("reads an expression", () => {
		expect(
			nuspecLicense(
				'<metadata><license type="expression">MIT OR Apache-2.0</license><licenseUrl>https://licenses.nuget.org/MIT</licenseUrl></metadata>',
			),
		).toEqual({ license: "MIT OR Apache-2.0" });
		expect(
			nuspecLicense(
				'<license version="1.0.0" type="expression"> MIT </license>',
			),
		).toEqual({ license: "MIT" });
	});

	it("says what a package gives instead of an expression", () => {
		expect(nuspecLicense('<license type="file">license.txt</license>')).toEqual(
			{ license: null, detail: "license file license.txt" },
		);
		expect(
			nuspecLicense("<licenseUrl>https://example.com/LICENSE</licenseUrl>"),
		).toEqual({
			license: null,
			detail: "license URL https://example.com/LICENSE",
		});
		expect(nuspecLicense("<metadata></metadata>")).toEqual({
			license: null,
			detail: "no license",
		});
	});
});

describe("nugetPackages", () => {
	const nuspecs = {
		"Npgsql 10.0.0": '<license type="expression">PostgreSQL</license>',
		"xunit 2.9.3": '<license type="expression">Apache-2.0</license>',
		"Fractions 7.3.0": '<license type="file">license.txt</license>',
	};
	const nuspecOf = (id, version) => nuspecs[`${id} ${version}`];
	const lockFile = (project, dependencies) => ({
		project,
		lock: { version: 1, dependencies },
	});

	it("ships the packages of the published projects only, each package once", () => {
		const packages = nugetPackages(
			[
				lockFile("backend/src/Sgc.Host", {
					"net10.0": {
						Npgsql: { type: "Transitive", resolved: "10.0.0" },
						"Sgc.Shared.Kernel": { type: "Project" },
					},
				}),
				lockFile("backend/tests/Sgc.Shared.Tests", {
					"net10.0": {
						npgsql: { type: "Transitive", resolved: "10.0.0" },
						xunit: { type: "Direct", resolved: "2.9.3" },
					},
				}),
				lockFile("backend/src/Sgc.AppHost", {
					"net10.0": { Fractions: { type: "Transitive", resolved: "7.3.0" } },
					"net10.0/linux-x64": {
						Fractions: { type: "Transitive", resolved: "7.3.0" },
					},
				}),
			],
			nuspecOf,
		);
		expect(packages).toEqual([
			{
				name: "Npgsql",
				version: "10.0.0",
				license: "PostgreSQL",
				shipped: true,
			},
			{
				name: "xunit",
				version: "2.9.3",
				license: "Apache-2.0",
				shipped: false,
			},
			{
				name: "Fractions",
				version: "7.3.0",
				license: null,
				detail: "license file license.txt",
				shipped: false,
			},
		]);
	});

	it("asks for a restore when a package isn't in the cache", () => {
		expect(() =>
			nugetPackages(
				[
					lockFile("backend/src/Sgc.Host", {
						"net10.0": { Missing: { type: "Direct", resolved: "1.0.0" } },
					}),
				],
				nuspecOf,
			),
		).toThrow(/Missing 1\.0\.0 .*dotnet restore/);
	});

	it("knows every project the Dockerfile publishes", () => {
		const dockerfile = readFileSync(path.join(root, "Dockerfile"), "utf8");
		const published = [...dockerfile.matchAll(/dotnet publish (\S+)/g)].map(
			(match) => match[1],
		);
		expect(published.sort()).toEqual([...publishedProjects].sort());
	});
});

describe("check", () => {
	const pkg = (name, license, shipped, version = "1.0.0") => ({
		name,
		version,
		license,
		shipped,
		...(license === null ? { detail: "no license field" } : {}),
	});
	const waiver = (fields) => ({
		ecosystem: "npm",
		adr: "ADR-0015",
		reason: "Checked.",
		...fields,
	});

	it("holds shipped packages to ADR-0015 and build-only ones to ADR-0026 too", () => {
		const result = check(
			[
				pkg("react", "MIT", true),
				pkg("caniuse-lite", "CC-BY-4.0", false),
				pkg("argparse", "Python-2.0", false),
				pkg("bundled", "CC-BY-4.0", true),
				pkg("tool", "GPL-3.0-only", false),
			],
			[],
			"npm",
		);
		expect(result.allowed.map((p) => p.name)).toEqual([
			"react",
			"caniuse-lite",
			"argparse",
		]);
		expect(result.refused).toEqual([
			{
				pkg: pkg("bundled", "CC-BY-4.0", true),
				reason: "CC-BY-4.0 isn't allowed for a package that ships (ADR-0015)",
			},
			{
				pkg: pkg("tool", "GPL-3.0-only", false),
				reason:
					"GPL-3.0-only isn't allowed for a build-only package (ADR-0015, ADR-0026)",
			},
		]);
	});

	it("waives a declared license whatever the version, and stops when the license changes", () => {
		const waivers = [waiver({ package: "lib", license: "SSPL-1.0" })];
		expect(
			check([pkg("lib", "SSPL-1.0", true, "2.0.0")], waivers, "npm").waived,
		).toHaveLength(1);

		const changed = check([pkg("lib", "BUSL-1.1", true)], waivers, "npm");
		expect(changed.refused).toHaveLength(1);
		expect(changed.unused).toEqual(waivers);
	});

	it("waives a declared license for one version, when the waiver names one", () => {
		const waivers = [
			waiver({ package: "lib", license: "SSPL-1.0", version: "1.0.0" }),
		];
		expect(
			check([pkg("lib", "SSPL-1.0", true)], waivers, "npm").waived,
		).toHaveLength(1);
		expect(
			check([pkg("lib", "SSPL-1.0", true, "1.0.1")], waivers, "npm").refused,
		).toHaveLength(1);
	});

	it("waives a package without a license expression by version only", () => {
		const waivers = [
			waiver({ package: "no-field", license: "MIT", version: "1.0.0" }),
		];
		expect(
			check([pkg("no-field", null, false)], waivers, "npm").waived,
		).toEqual([{ pkg: pkg("no-field", null, false), waiver: waivers[0] }]);

		const updated = check(
			[pkg("no-field", null, false, "1.1.0")],
			waivers,
			"npm",
		);
		expect(updated.refused).toEqual([
			{
				pkg: pkg("no-field", null, false, "1.1.0"),
				reason:
					"no license expression (no license field): read its license, then waive this version",
			},
		]);

		// Without a version, the waiver can't tell whether a new version's license file changed.
		const unpinned = [waiver({ package: "no-field", license: "MIT" })];
		expect(
			check([pkg("no-field", null, false)], unpinned, "npm").refused,
		).toHaveLength(1);
	});

	it("treats a text that isn't an expression like no license", () => {
		const text = pkg("odd", "SEE LICENSE IN LICENSE", true);
		expect(check([text], [], "npm").refused[0].reason).toBe(
			'no license expression ("SEE LICENSE IN LICENSE"): read its license, then waive this version',
		);
		expect(
			check(
				[text],
				[waiver({ package: "odd", license: "MIT", version: "1.0.0" })],
				"npm",
			).waived,
		).toHaveLength(1);
	});

	it("reports a waiver that nothing needs, its own ecosystem's only", () => {
		const unneeded = waiver({ package: "react", license: "MIT" });
		const otherEcosystem = waiver({
			ecosystem: "nuget",
			package: "Fractions",
			license: "BSD-2-Clause",
			version: "7.3.0",
		});
		const result = check(
			[pkg("react", "MIT", true)],
			[unneeded, otherEcosystem],
			"npm",
		);
		expect(result.allowed).toHaveLength(1);
		expect(result.unused).toEqual([unneeded]);
	});

	it("matches NuGet ids without case, npm names exactly", () => {
		const nuget = waiver({
			ecosystem: "nuget",
			package: "fractions",
			license: "BSD-2-Clause",
			version: "7.3.0",
		});
		expect(
			check([pkg("Fractions", null, false, "7.3.0")], [nuget], "nuget").waived,
		).toHaveLength(1);

		const npm = waiver({ package: "Lib", license: "SSPL-1.0" });
		expect(
			check([pkg("lib", "SSPL-1.0", true)], [npm], "npm").refused,
		).toHaveLength(1);
	});
});

describe("parseWaivers", () => {
	const valid = {
		ecosystem: "npm",
		package: "lib",
		license: "MIT",
		adr: "ADR-0015",
		reason: "Checked.",
	};

	it("accepts complete waivers, with or without a version", () => {
		const waivers = [valid, { ...valid, version: "1.0.0" }];
		expect(parseWaivers({ waivers })).toEqual(waivers);
	});

	it.each([
		[{ ...valid, ecosystem: "pypi" }, /`ecosystem`/],
		[{ ...valid, package: "" }, /`package` is missing/],
		[{ ...valid, license: undefined }, /`license` is missing/],
		[{ ...valid, reason: "  " }, /`reason` is missing/],
		[{ ...valid, adr: "0015" }, /`adr`/],
		[{ ...valid, adr: undefined }, /`adr`/],
		[{ ...valid, version: "" }, /`version`/],
	])("refuses %j", (waiver, message) => {
		expect(() => parseWaivers({ waivers: [valid, waiver] })).toThrow(
			new RegExp(`waiver 2: .*${message.source}`),
		);
	});

	it("refuses a file without a list", () => {
		expect(() => parseWaivers({})).toThrow(/must be a list/);
	});

	it("reads the repository's waivers, each citing an ADR that exists", () => {
		const waivers = parseWaivers(
			JSON.parse(
				readFileSync(path.join(root, "deploy/license-waivers.json"), "utf8"),
			),
		);
		const adrs = readdirSync(path.join(root, "docs/adr"));
		for (const { adr } of waivers) {
			expect(adrs.some((file) => file.startsWith(`${adr.slice(4)}-`))).toBe(
				true,
			);
		}
	});
});

describe("report", () => {
	it("counts each license, then lists the waivers and the problems", () => {
		const packages = [
			{ name: "a", version: "1", license: "MIT", shipped: true },
			{ name: "b", version: "1", license: "MIT", shipped: false },
			{ name: "c", version: "1", license: "A | B", shipped: false },
			{
				name: "d",
				version: "1",
				license: null,
				detail: "no license field",
				shipped: false,
			},
		];
		const waiver = {
			ecosystem: "npm",
			package: "d",
			version: "1",
			license: "MIT",
			adr: "ADR-0015",
			reason: "Its LICENSE file is MIT.",
		};
		const stale = { ...waiver, package: "gone" };
		const result = check(packages, [waiver, stale], "npm");
		const { lines, summary } = report(packages, result, "npm");

		expect(lines).toEqual([
			"npm: 4 packages, 1 shipped and 3 build-only.",
			"2 allowed, 1 waived, 1 refused, 1 unused waivers.",
			'✗ c 1 (build-only): no license expression ("A | B"): read its license, then waive this version.',
			"✗ Unused waiver: gone 1 (MIT). Remove it from deploy/license-waivers.json.",
		]);
		expect(summary).toContain("| MIT | 1 | 1 |");
		expect(summary).toContain("| A \\| B | 0 | 1 |");
		expect(summary).toContain("| none (no license field) | 0 | 1 |");
		expect(summary).toContain(
			"| d | 1 | MIT | ADR-0015 | Its LICENSE file is MIT. |",
		);
		expect(summary).toContain("- Unused waiver: gone 1 (MIT).");
		expect(summary.endsWith("\n\n")).toBe(true);
	});
});
