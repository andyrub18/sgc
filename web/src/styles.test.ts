import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import {
	type AccentPalette,
	accentPalette,
	accentVariables,
	themeSurfaces,
} from "./lib/accent-palette";
import { contrastRatio, nearBlack } from "./lib/contrast";

// Not `new URL("./styles.css", import.meta.url)`: Vite turns that into the URL it serves the file at.
const src = path.dirname(fileURLToPath(import.meta.url));
const css = readFileSync(path.join(src, "styles.css"), "utf8");

// `#fff` as `#ffffff`.
const longHex = (value: string) =>
	value.length === 4
		? `#${[...value.slice(1)].map((digit) => digit + digit).join("")}`
		: value.toLowerCase();

/** A theme's variables, as `styles.css` sets them: `:root` for light, `.dark` for dark. */
function themeVariables(theme: "light" | "dark"): Record<string, string> {
	const block = css.match(
		theme === "light" ? /\n {2}:root \{([^}]*)\}/ : /\n {2}\.dark \{([^}]*)\}/,
	)?.[1];
	if (block === undefined) throw new Error(`no ${theme} block in styles.css`);
	return Object.fromEntries(
		[...block.matchAll(/--([\w-]+):\s*(#[0-9a-fA-F]{3,6});/g)].map(
			([, name, value]) => [name, longHex(value)],
		),
	);
}

describe("styles.css", () => {
	it.each([
		"light",
		"dark",
	] as const)("has the %s theme's surfaces that the accent palette writes on", (theme) => {
		const variables = themeVariables(theme);
		expect({
			bg: variables.bg,
			surf: variables.surf,
			surf2: variables.surf2,
			sidebar: variables.sidebar,
		}).toEqual(themeSurfaces[theme]);
	});

	it("writes the light theme's text in the near-black the API checks an accent against", () => {
		expect(themeVariables("light").text).toBe(nearBlack);
	});

	// Without an organization (the landing page, the not-found page), the theme's own accent applies: it meets the same rules.
	it.each([
		"light",
		"dark",
	] as const)("has %s default accent colors that meet the tenant accent's rules", (theme) => {
		const v = themeVariables(theme);
		const surfaces = [v.bg, v.surf, v.surf2, v.sidebar];
		expect(contrastRatio(v.onAccent, v.accent)).toBeGreaterThanOrEqual(4.5);
		for (const background of [...surfaces, v.accentL]) {
			expect(contrastRatio(v.accentT, background)).toBeGreaterThanOrEqual(4.5);
		}
		for (const background of [v.sidebar, v.sbActive]) {
			expect(contrastRatio(v.sbActiveT, background)).toBeGreaterThanOrEqual(
				4.5,
			);
		}
	});

	it("maps the tenant's palette onto the theme's variables, per theme", () => {
		const block = (selector: string) =>
			Object.fromEntries(
				[
					...(
						css.match(new RegExp(`\\n {2}${selector} \\{([^}]*)\\}`))?.[1] ?? ""
					).matchAll(/--(\w+): var\(--([\w-]+)\);/g),
				].map(([, name, value]) => [name, value]),
			);
		expect(block("\\.tenant-accent")).toEqual({
			accent: "tenant-accent",
			onAccent: "tenant-on-accent",
			accentL: "tenant-tint-light",
			accentT: "tenant-text-light",
			sbActive: "tenant-tint-light",
			sbActiveT: "tenant-text-light",
		});
		expect(block("\\.dark \\.tenant-accent")).toEqual({
			accentL: "tenant-tint-dark",
			accentT: "tenant-text-dark",
			sbActive: "tenant-tint-dark",
			sbActiveT: "tenant-text-dark",
		});
	});

	it("gives the page the theme's background and text color", () => {
		expect(css).toMatch(
			/\n {2}body \{\s*background-color: var\(--bg\);\s*color: var\(--text\);/,
		);
	});

	it("draws the focus ring in the accent's text color, which reaches 3:1 on the surfaces", () => {
		expect(css).toMatch(
			/:focus-visible \{\s*outline: 2px solid var\(--accentT\)/,
		);
	});

	it("uses every variable of the tenant's palette", () => {
		const variables = accentVariables(
			accentPalette("#1d4ed8") as AccentPalette,
		);
		for (const name of Object.keys(variables)) {
			expect(css).toContain(`var(${name})`);
		}
	});
});

describe("components", () => {
	const sources = readdirSync(src, {
		recursive: true,
		encoding: "utf8",
	})
		.filter(
			(file) =>
				/\.tsx?$/.test(file) &&
				!file.endsWith(".d.ts") &&
				!file.includes(".test."),
		)
		.map((file) => ({
			file,
			source: readFileSync(path.join(src, file), "utf8"),
		}));

	it("color with the theme's tokens, never a raw hex color", () => {
		expect(sources.map(({ file }) => file)).toEqual(
			expect.arrayContaining([
				"components/toolbar.ts",
				"routes/index.tsx",
				"routes/_main.tsx",
			]),
		);
		expect(sources.length).toBeGreaterThan(40);
		const rawHex = sources.flatMap(({ file, source }) =>
			[
				// In a class (`bg-[#1d4ed8]`), or in an inline style's string (`"radial-gradient(#fff …)"`).
				...source.matchAll(/\[[^\]\n]*#[0-9a-fA-F]{3,8}\b[^\]\n]*\]/g),
				...source.matchAll(/style=\{\{[^}]*#[0-9a-fA-F]{3,8}\b[^}]*\}\}/g),
			].map(([match]) => `${file}: ${match}`),
		);
		expect(rawHex).toEqual([]);
	});

	it("writes on the accent in its on-accent color", () => {
		const fills = sources.flatMap(({ file, source }) =>
			[...source.matchAll(/"[^"\n]*\bbg-accent\b(?!-)[^"\n]*"/g)]
				.filter(([classes]) => !classes.includes("text-on-accent"))
				.map(([classes]) => `${file}: ${classes}`),
		);
		expect(fills).toEqual([]);
	});

	it("draw text, icons and focus rings in the accent's text color, never the accent itself", () => {
		const accentAsText = sources.flatMap(({ file, source }) =>
			[
				...source.matchAll(/\b(?:text|outline)-accent\b(?!-)|var\(--accent\)/g),
			].map(([match]) => `${file}: ${match}`),
		);
		expect(accentAsText).toEqual([]);
	});
});
