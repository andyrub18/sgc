// Checks what each page of the shell downloads on a first visit against the budget in docs/UI.md
// (Performance budget), and that the landing page loads no other page's messages. Run it after `npm run build`:
// it reads the build manifest (vite.config.ts sets build.manifest) and the messages in each file
// (scripts/message-report.mjs), and gzips each file a page loads.

import { readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { gzipSync } from "node:zlib";
import { reportFile } from "./message-report.mjs";

/** Gzip bytes per page. Change them together with docs/UI.md. */
export const budget = { js: 150 * 1024, css: 20 * 1024 };

const shell = "src/routes/_main.tsx";

/** The pages held to the budget, by the route files whose chunks they load besides the entry (index.html). */
export const pages = {
	landing: ["src/routes/index.tsx"],
	dashboard: [shell, "src/routes/_main/dashboard.tsx"],
	organization: [shell, "src/routes/_main/organization/index.tsx"],
	import: [shell, "src/routes/_main/organization/import.tsx"],
	users: [shell, "src/routes/_main/users/index.tsx"],
	user: [shell, "src/routes/_main/users/$userId.tsx"],
	roles: [shell, "src/routes/_main/roles/index.tsx"],
	role: [shell, "src/routes/_main/roles/$roleId.tsx"],
	audit: [shell, "src/routes/_main/audit.tsx"],
};

/** Phase 0's page over the budget, which only covered the landing page and the dashboard then: its form is the page. No new page goes here. */
export const pagesOverBudget = ["src/routes/_main/settings.tsx"];

/** What no page waits for, loaded after it. A plain import of one of them anywhere would bring it back into the pages. */
export const loadedLater = ["src/api/server-error-messages.ts"];

/**
 * The messages the landing page shows, by the start of their keys: its own, those of its language and theme buttons, the page
 * for an unknown address, and the refused sign-ins (features/session/sign-in-errors.ts). The first visit loads nothing else,
 * so another page's messages, or a new error code's, never make it slower.
 */
export const landingMessages = [
	"login_",
	"theme_",
	"notFound_",
	"err_unknown",
	"err_identity_user_not_invited",
	"err_identity_user_deactivated",
];

/**
 * The files a page loads: the entry, all of its routes' chunks, and everything they import, each once.
 * Dynamic imports load later, so they don't count.
 * @param {Record<string, { file: string, imports?: string[], css?: string[] }>} manifest
 * @param {string[]} routeFiles
 */
export function pageFiles(manifest, routeFiles) {
	const keys = ["index.html"];
	for (const route of routeFiles) {
		const routeKeys = Object.keys(manifest).filter(
			(key) => key === route || key.startsWith(`${route}?`),
		);
		if (routeKeys.length === 0) {
			throw new Error(
				`${route} isn't in the build manifest: update the pages in scripts/check-size.mjs.`,
			);
		}
		keys.push(...routeKeys);
	}

	const js = new Set();
	const css = new Set();
	const seen = new Set();
	const visit = (key) => {
		if (seen.has(key)) return;
		seen.add(key);
		const chunk = manifest[key];
		if (!chunk) throw new Error(`${key} isn't in the build manifest.`);
		js.add(chunk.file);
		for (const file of chunk.css ?? []) css.add(file);
		for (const imported of chunk.imports ?? []) visit(imported);
	};
	for (const key of keys) visit(key);

	return { js: [...js], css: [...css] };
}

/**
 * The shell's pages that nobody measures: a new route must be in `pages`.
 * @param {Record<string, unknown>} manifest
 * @param {Record<string, string[]>} pagesToMeasure
 * @param {string[]} exempt
 */
export function unmeasuredRoutes(manifest, pagesToMeasure, exempt) {
	const known = new Set([...Object.values(pagesToMeasure).flat(), ...exempt]);
	const routes = Object.keys(manifest)
		.map((key) => key.split("?")[0])
		.filter((file) => file.startsWith("src/routes/_main/"));
	return [...new Set(routes)].filter((file) => !known.has(file)).sort();
}

/**
 * The modules that should load after the pages, and that a page's files hold, or that the build no longer keeps apart.
 * @param {Parameters<typeof pageFiles>[0]} manifest
 * @param {Record<string, string[]>} pagesToMeasure
 * @param {string[]} modules
 */
export function loadedTooEarly(manifest, pagesToMeasure, modules) {
	const files = new Set(
		Object.values(pagesToMeasure).flatMap(
			(routeFiles) => pageFiles(manifest, routeFiles).js,
		),
	);
	return modules.filter(
		(module) => !manifest[module] || files.has(manifest[module].file),
	);
}

/**
 * Measures each page's JavaScript and CSS against the limits.
 * @param {Parameters<typeof pageFiles>[0]} manifest
 * @param {Record<string, string[]>} pagesToMeasure
 * @param {(file: string) => number} sizeOf the file's gzip size in bytes
 * @param {{ js: number, css: number }} limits
 */
export function measure(manifest, pagesToMeasure, sizeOf, limits) {
	return Object.entries(pagesToMeasure).flatMap(([page, routeFiles]) => {
		const files = pageFiles(manifest, routeFiles);
		return /** @type {const} */ (["js", "css"]).map((kind) => {
			const sizes = files[kind]
				.map((file) => ({ file, bytes: sizeOf(file) }))
				.sort((a, b) => b.bytes - a.bytes);
			const total = sizes.reduce((sum, size) => sum + size.bytes, 0);
			return {
				page,
				kind,
				total,
				limit: limits[kind],
				over: total > limits[kind],
				files: sizes,
			};
		});
	});
}

/**
 * The messages that a page's files hold and that aren't its own.
 * @param {Record<string, string[]>} messages the messages in each file (message-report.mjs)
 * @param {string[]} files the page's JavaScript files
 * @param {string[]} allowed the start of each key the page may load
 */
export function foreignMessages(messages, files, allowed) {
	const loaded = files.flatMap((file) => messages[file] ?? []);
	if (loaded.length === 0) {
		throw new Error(
			"The page loads no message at all: the build's message report no longer finds them (scripts/message-report.mjs).",
		);
	}
	return loaded
		.filter((key) => !allowed.some((start) => key.startsWith(start)))
		.sort();
}

const kb = (bytes) => `${(bytes / 1024).toFixed(1)} KB`;

function main() {
	const dist = path.resolve(
		path.dirname(fileURLToPath(import.meta.url)),
		"../dist",
	);
	const readJson = (file) =>
		JSON.parse(readFileSync(path.join(dist, file), "utf8"));
	let manifest;
	let messages;
	try {
		manifest = readJson(".vite/manifest.json");
		messages = readJson(reportFile);
	} catch {
		console.error(
			"No build manifest or message report in dist/.vite: run `npm run build` first.",
		);
		process.exit(1);
	}

	const sizeOf = (file) =>
		gzipSync(readFileSync(path.join(dist, file)), { level: 9 }).length;
	const results = measure(manifest, pages, sizeOf, budget);

	for (const result of results) {
		const mark = result.over ? "✗" : "✓";
		console.log(
			`${mark} ${result.page} ${result.kind}: ${kb(result.total)} of ${kb(result.limit)} (gzip)`,
		);
		if (result.over) {
			for (const { file, bytes } of result.files) {
				console.log(`    ${kb(bytes).padStart(9)}  ${file}`);
			}
		}
	}

	const foreign = foreignMessages(
		messages,
		pageFiles(manifest, pages.landing).js,
		landingMessages,
	);
	console.log(
		foreign.length === 0
			? "✓ landing messages: only its own"
			: `✗ landing messages: ${foreign.length} of other pages`,
	);
	for (const key of foreign) console.log(`    ${key}`);

	const unmeasured = unmeasuredRoutes(manifest, pages, pagesOverBudget);
	if (unmeasured.length > 0) {
		console.error(
			`Pages held to no budget: ${unmeasured.join(", ")}. Add them to pages in scripts/check-size.mjs.`,
		);
	}
	const early = loadedTooEarly(manifest, pages, loadedLater);
	if (early.length > 0) {
		console.error(
			`Loaded with a page instead of after it: ${early.join(", ")}. Find the plain import of it: only a dynamic import() keeps it apart.`,
		);
	}
	const over = results.some((result) => result.over);
	if (over) {
		console.error(
			"Over the budget. Load the heavy code on its own route, or a form with its dialog, or raise the budget in docs/UI.md and here, with a reason in the PR.",
		);
	}
	if (foreign.length > 0) {
		console.error(
			"The landing page loads messages it doesn't show. Find what it imports that shows them (such as api/error-messages.ts), or a use of `m` other than m.<key>. If it does show them, add them to landingMessages in scripts/check-size.mjs.",
		);
	}
	if (over || [foreign, unmeasured, early].some((list) => list.length > 0)) {
		process.exit(1);
	}
}

if (process.argv[1] === fileURLToPath(import.meta.url)) main();
