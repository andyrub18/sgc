// Checks what each page of the shell downloads on a first visit against the budget in docs/UI.md
// (Performance budget). Run it after `npm run build`: it reads the build manifest (vite.config.ts sets
// build.manifest) and gzips each file a page loads.

import { readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { gzipSync } from "node:zlib";

/** Gzip bytes per page. Change them together with docs/UI.md. */
export const budget = { js: 150 * 1024, css: 20 * 1024 };

/** The shell's pages, by the route files whose chunks they load besides the entry (index.html). */
export const pages = {
	landing: ["src/routes/index.tsx"],
	dashboard: ["src/routes/_main.tsx", "src/routes/_main/dashboard.tsx"],
};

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

const kb = (bytes) => `${(bytes / 1024).toFixed(1)} KB`;

function main() {
	const dist = path.resolve(
		path.dirname(fileURLToPath(import.meta.url)),
		"../dist",
	);
	let manifest;
	try {
		manifest = JSON.parse(
			readFileSync(path.join(dist, ".vite/manifest.json"), "utf8"),
		);
	} catch {
		console.error(
			"No build manifest in dist/.vite: run `npm run build` first.",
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

	if (results.some((result) => result.over)) {
		console.error(
			"Over the budget. Load the heavy code on its own route, or raise the budget in docs/UI.md and here, with a reason in the PR.",
		);
		process.exit(1);
	}
}

if (process.argv[1] === fileURLToPath(import.meta.url)) main();
