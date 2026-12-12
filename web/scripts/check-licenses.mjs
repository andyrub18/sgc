// The license gate (ADR-0015, ADR-0026). Checks the license of every package that SGC's lock files resolve:
// ADR-0015's list for the packages that ship, and ADR-0026's too for those that only build or test SGC.
// Any other package passes only with a waiver in deploy/license-waivers.json.
//
//   npm run licenses                            the npm packages of web/package-lock.json
//   node web/scripts/check-licenses.mjs nuget   the NuGet packages of backend's packages.lock.json files, after a restore
//
// In GitHub Actions it also writes its report to the run's summary.

import { appendFileSync, readdirSync, readFileSync } from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";

/** ADR-0015: allowed for every package. Change it only with an ADR. */
export const allowed = [
	"MIT",
	"Apache-2.0",
	"BSD-2-Clause",
	"BSD-3-Clause",
	"ISC",
	"MS-PL",
	"PostgreSQL",
	"Zlib",
	"0BSD",
	"Unlicense",
	"MPL-2.0",
	// LGPL's deprecated ids mean the same as the `-only` ones.
	"LGPL-2.1",
	"LGPL-2.1-only",
	"LGPL-2.1-or-later",
	"LGPL-3.0",
	"LGPL-3.0-only",
	"LGPL-3.0-or-later",
];

/** ADR-0026: also allowed for a package that never ships. */
export const allowedBuildOnly = [
	"MIT-0",
	"CC0-1.0",
	"BlueOak-1.0.0",
	"Python-2.0",
	"CC-BY-4.0",
];

/** The projects that the Dockerfile publishes into the images (I6): every package in their lock files ships. */
export const publishedProjects = [
	"backend/src/Sgc.Host",
	"backend/src/Sgc.MigrationService",
];

/**
 * @typedef {{ name: string, version: string, license: string | null, shipped: boolean, detail?: string }} Package
 *   `license` is what the package declares, `null` if it declares nothing; `detail` then says what it gives instead.
 * @typedef {{ ecosystem: "npm" | "nuget", package: string, version?: string, license: string, adr: string, reason: string }} Waiver
 */

/**
 * Whether an SPDX license expression lets us use the package: `OR` needs one side allowed, `AND` both.
 * `WITH` adds an exception, which only grants more, so its license decides; so does a license's `+` (or later).
 * Returns `undefined` when the text isn't an expression, such as "SEE LICENSE IN LICENSE.md".
 * @param {string} expression
 * @param {ReadonlySet<string>} licenses the allowed ids, in lower case: SPDX ids don't depend on case
 * @returns {boolean | undefined}
 */
export function satisfies(expression, licenses) {
	const tokens = expression.match(/[()]|[^\s()]+/g) ?? [];
	let at = 0;
	const next = () => tokens[at]?.toUpperCase();
	const isId = (token) =>
		token !== undefined &&
		/^[A-Za-z0-9.:+-]+$/.test(token) &&
		!["AND", "OR", "WITH"].includes(token.toUpperCase());

	const license = () => {
		const token = tokens[at++];
		if (token === "(") {
			const value = or();
			if (tokens[at++] !== ")") throw new SyntaxError("missing )");
			return value;
		}
		if (!isId(token)) throw new SyntaxError(`unexpected ${token}`);
		if (next() === "WITH") {
			at++;
			if (!isId(tokens[at++])) throw new SyntaxError("missing exception");
		}
		return licenses.has(token.replace(/\+$/, "").toLowerCase());
	};
	// Each side is parsed before the result is combined, so that the whole text is checked.
	const and = () => {
		let value = license();
		while (next() === "AND") {
			at++;
			value = license() && value;
		}
		return value;
	};
	const or = () => {
		let value = and();
		while (next() === "OR") {
			at++;
			value = and() || value;
		}
		return value;
	};

	try {
		const value = or();
		return at === tokens.length ? value : undefined;
	} catch (error) {
		if (error instanceof SyntaxError) return undefined;
		throw error;
	}
}

/**
 * Keeps one package per name and version. It ships if any of its copies does.
 * @param {Package[]} packages
 * @param {(name: string) => string} key
 */
function distinct(packages, key) {
	/** @type {Map<string, Package>} */
	const byKey = new Map();
	for (const pkg of packages) {
		const id = `${key(pkg.name)}@${pkg.version}`;
		const seen = byKey.get(id);
		if (seen) seen.shipped ||= pkg.shipped;
		else byKey.set(id, { ...pkg });
	}
	return [...byKey.values()];
}

/**
 * The packages of an npm lockfile (version 2 or 3). A package marked `dev` is reached only through development dependencies.
 * @param {{ lockfileVersion: number, packages: Record<string, { name?: string, version?: string, license?: unknown, dev?: boolean, link?: boolean }> }} lock
 * @returns {Package[]}
 */
export function npmPackages(lock) {
	if (!(lock.lockfileVersion >= 2)) {
		throw new Error(
			"The npm lockfile has no licenses before version 2: run npm install with npm 7 or later.",
		);
	}
	const prefix = "node_modules/";
	const packages = Object.entries(lock.packages)
		// "" is SGC's own package. A link points to a folder of the repository.
		.filter(([key, entry]) => key !== "" && !entry.link)
		.map(([key, entry]) => ({
			// An alias's folder isn't the package's name, so the lockfile also gives its name.
			name: entry.name ?? key.slice(key.lastIndexOf(prefix) + prefix.length),
			version: entry.version ?? "",
			...(typeof entry.license === "string"
				? { license: entry.license }
				: { license: null, detail: "no license field" }),
			shipped: entry.dev !== true,
		}));
	return distinct(packages, (name) => name);
}

/**
 * What a .nuspec declares: its SPDX expression, or `null` and what it gives instead.
 * @param {string} nuspec
 * @returns {{ license: string | null, detail?: string }}
 */
export function nuspecLicense(nuspec) {
	const license = nuspec.match(/<license\b([^>]*)>([^<]*)<\/license>/);
	if (license) {
		const value = license[2].trim();
		return /\btype="expression"/.test(license[1])
			? { license: value }
			: { license: null, detail: `license file ${value}` };
	}
	const url = nuspec.match(/<licenseUrl>([^<]*)<\/licenseUrl>/);
	return {
		license: null,
		detail: url ? `license URL ${url[1].trim()}` : "no license",
	};
}

/**
 * The NuGet packages of the backend's lock files. A package ships if a published project's lock file has it:
 * that lock file lists every package the project's output gets, through project references too.
 * @param {{ project: string, lock: { dependencies: Record<string, Record<string, { type: string, resolved?: string }>> } }[]} lockFiles
 *   each project's folder from the repository's root, with forward slashes, and its lock file
 * @param {(id: string, version: string) => string | undefined} nuspecOf the package's .nuspec, from the NuGet cache
 * @returns {Package[]}
 */
export function nugetPackages(lockFiles, nuspecOf) {
	const packages = lockFiles.flatMap(({ project, lock }) =>
		// One section per target framework, and per runtime if a project has any.
		Object.values(lock.dependencies).flatMap((section) =>
			Object.entries(section)
				.filter(([, entry]) => entry.type !== "Project")
				.map(([name, entry]) => ({
					name,
					version: entry.resolved ?? "",
					license: null,
					shipped: publishedProjects.includes(project),
				})),
		),
	);
	return distinct(packages, (name) => name.toLowerCase()).map((pkg) => {
		const nuspec = nuspecOf(pkg.name, pkg.version);
		if (nuspec === undefined) {
			throw new Error(
				`${pkg.name} ${pkg.version} isn't in the NuGet cache: run \`dotnet restore\` at the repository root first.`,
			);
		}
		return { ...pkg, ...nuspecLicense(nuspec) };
	});
}

/**
 * Reads deploy/license-waivers.json, and refuses a waiver that lacks what ADR-0015 and ADR-0026 ask for.
 * @param {unknown} json
 * @returns {Waiver[]}
 */
export function parseWaivers(json) {
	const waivers = /** @type {{ waivers?: unknown }} */ (json)?.waivers;
	if (!Array.isArray(waivers)) {
		throw new Error("deploy/license-waivers.json: `waivers` must be a list.");
	}
	const text = (value) => typeof value === "string" && value.trim() !== "";
	waivers.forEach((waiver, index) => {
		const problems = [];
		if (waiver.ecosystem !== "npm" && waiver.ecosystem !== "nuget") {
			problems.push('`ecosystem` is "npm" or "nuget"');
		}
		for (const field of ["package", "license", "reason"]) {
			if (!text(waiver[field])) problems.push(`\`${field}\` is missing`);
		}
		if (waiver.version !== undefined && !text(waiver.version)) {
			problems.push("`version`, when given, is a version");
		}
		if (typeof waiver.adr !== "string" || !/^ADR-\d{4}$/.test(waiver.adr)) {
			problems.push('`adr` names an ADR, such as "ADR-0015"');
		}
		if (problems.length > 0) {
			throw new Error(
				`deploy/license-waivers.json, waiver ${index + 1}: ${problems.join(", ")}.`,
			);
		}
	});
	return waivers;
}

/**
 * Checks each package against the allowed licenses, then against the waivers (ADR-0026, Waivers).
 * A package that declares a license expression is waived by its name and that expression, whatever its version.
 * One that declares none, or a text that isn't an expression, is waived by its name and version: its file must be read again.
 * @param {Package[]} packages
 * @param {Waiver[]} waivers all of them: only the ecosystem's count
 * @param {"npm" | "nuget"} ecosystem
 */
export function check(packages, waivers, ecosystem) {
	const lower = (id) => id.toLowerCase();
	const forShipped = new Set(allowed.map(lower));
	const forBuildOnly = new Set([...allowed, ...allowedBuildOnly].map(lower));
	// NuGet's ids don't depend on case, npm's names are lower case.
	const sameName = (a, b) =>
		ecosystem === "nuget" ? lower(a) === lower(b) : a === b;
	const own = waivers.filter((waiver) => waiver.ecosystem === ecosystem);
	const used = new Set();

	const allowedPackages = [];
	const waived = [];
	const refused = [];
	for (const pkg of packages) {
		const verdict =
			pkg.license === null
				? undefined
				: satisfies(pkg.license, pkg.shipped ? forShipped : forBuildOnly);
		if (verdict === true) {
			allowedPackages.push(pkg);
			continue;
		}
		const hasExpression = verdict === false;
		const waiver = own.find(
			(candidate) =>
				sameName(candidate.package, pkg.name) &&
				(hasExpression
					? candidate.license === pkg.license &&
						(candidate.version === undefined ||
							candidate.version === pkg.version)
					: candidate.version === pkg.version),
		);
		if (waiver) {
			used.add(waiver);
			waived.push({ pkg, waiver });
			continue;
		}
		const lists = pkg.shipped
			? "a package that ships (ADR-0015)"
			: "a build-only package (ADR-0015, ADR-0026)";
		refused.push({
			pkg,
			reason: hasExpression
				? `${pkg.license} isn't allowed for ${lists}`
				: `no license expression (${pkg.detail ?? `"${pkg.license}"`}): read its license, then waive this version`,
		});
	}

	return {
		allowed: allowedPackages,
		waived,
		refused,
		unused: own.filter((waiver) => !used.has(waiver)),
	};
}

/**
 * The report: a line per problem for the log, and tables for the run's summary.
 * @param {Package[]} packages
 * @param {ReturnType<typeof check>} result
 * @param {"npm" | "nuget"} ecosystem
 */
export function report(packages, result, ecosystem) {
	const shipped = packages.filter((pkg) => pkg.shipped).length;
	const label = (pkg) => pkg.license ?? `none (${pkg.detail})`;
	const lines = [
		`${ecosystem}: ${packages.length} packages, ${shipped} shipped and ${packages.length - shipped} build-only.`,
		`${result.allowed.length} allowed, ${result.waived.length} waived, ${result.refused.length} refused, ${result.unused.length} unused waivers.`,
		...result.refused.map(
			({ pkg, reason }) =>
				`✗ ${pkg.name} ${pkg.version} (${pkg.shipped ? "ships" : "build-only"}): ${reason}.`,
		),
		...result.unused.map(
			(waiver) =>
				`✗ Unused waiver: ${waiver.package}${waiver.version ? ` ${waiver.version}` : ""} (${waiver.license}). Remove it from deploy/license-waivers.json.`,
		),
	];

	/** @type {Map<string, { shipped: number, buildOnly: number }>} */
	const counts = new Map();
	for (const pkg of packages) {
		const count = counts.get(label(pkg)) ?? { shipped: 0, buildOnly: 0 };
		if (pkg.shipped) count.shipped++;
		else count.buildOnly++;
		counts.set(label(pkg), count);
	}
	const cell = (value) => String(value).replaceAll("|", "\\|");
	const summary = [
		`### Licenses: ${ecosystem}`,
		"",
		"| License | Shipped | Build-only |",
		"| --- | --: | --: |",
		...[...counts]
			.sort(
				([, a], [, b]) => b.shipped + b.buildOnly - (a.shipped + a.buildOnly),
			)
			.map(
				([license, count]) =>
					`| ${cell(license)} | ${count.shipped} | ${count.buildOnly} |`,
			),
	];
	if (result.waived.length > 0) {
		summary.push(
			"",
			"Waived:",
			"",
			"| Package | Version | License | ADR | Reason |",
			"| --- | --- | --- | --- | --- |",
			...result.waived.map(
				({ pkg, waiver }) =>
					`| ${cell(pkg.name)} | ${cell(pkg.version)} | ${cell(waiver.license)} | ${waiver.adr} | ${cell(waiver.reason)} |`,
			),
		);
	}
	if (result.refused.length > 0 || result.unused.length > 0) {
		summary.push(
			"",
			"Refused:",
			"",
			...lines.slice(2).map((line) => `- ${line.replace(/^✗ /, "")}`),
		);
	}

	// A blank line at the end, so that the next ecosystem's report starts its own block.
	return { lines, summary: `${summary.join("\n")}\n\n` };
}

/** Every packages.lock.json under backend/, with its project's folder. */
function backendLockFiles(root) {
	return readdirSync(path.join(root, "backend"), { recursive: true })
		.map((file) => String(file).split(path.sep).join("/"))
		.filter((file) => file.endsWith("/packages.lock.json"))
		.filter((file) => !/(^|\/)(bin|obj)\//.test(file))
		.map((file) => ({
			project: `backend/${path.posix.dirname(file)}`,
			lock: JSON.parse(readFileSync(path.join(root, "backend", file), "utf8")),
		}));
}

/** Reads a package's .nuspec from NuGet's global packages folder, where a restore puts it. */
function nugetCache() {
	const folder =
		process.env.NUGET_PACKAGES || path.join(os.homedir(), ".nuget", "packages");
	return (id, version) => {
		const lowerId = id.toLowerCase();
		try {
			return readFileSync(
				path.join(folder, lowerId, version.toLowerCase(), `${lowerId}.nuspec`),
				"utf8",
			);
		} catch {
			return undefined;
		}
	};
}

function main() {
	const ecosystem = process.argv[2];
	if (ecosystem !== "npm" && ecosystem !== "nuget") {
		console.error("Usage: node check-licenses.mjs npm|nuget");
		process.exit(2);
	}
	const root = path.resolve(
		path.dirname(fileURLToPath(import.meta.url)),
		"../..",
	);
	const readJson = (file) =>
		JSON.parse(readFileSync(path.join(root, file), "utf8"));

	let packages;
	let result;
	try {
		const waivers = parseWaivers(readJson("deploy/license-waivers.json"));
		packages =
			ecosystem === "npm"
				? npmPackages(readJson("web/package-lock.json"))
				: nugetPackages(backendLockFiles(root), nugetCache());
		result = check(packages, waivers, ecosystem);
	} catch (error) {
		console.error(error instanceof Error ? error.message : error);
		process.exit(1);
	}

	const { lines, summary } = report(packages, result, ecosystem);
	for (const line of lines) console.log(line);
	if (process.env.GITHUB_STEP_SUMMARY) {
		appendFileSync(process.env.GITHUB_STEP_SUMMARY, summary);
	}

	if (result.refused.length > 0 || result.unused.length > 0) {
		console.error(
			"License gate failed. Replace the package, or waive it in deploy/license-waivers.json with the ADR that allows it (ADR-0015, ADR-0026).",
		);
		process.exit(1);
	}
}

if (process.argv[1] === fileURLToPath(import.meta.url)) main();
