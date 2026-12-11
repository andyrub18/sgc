import { describe, expect, it } from "vitest";
import {
	type AccentPalette,
	accentPalette,
	accentVariables,
	mix,
	themeSurfaces,
} from "./accent-palette";
import { contrastRatio, hasReadableText, nearBlack } from "./contrast";

// What each theme's accent text sits on: its surfaces, and the tint.
const backgrounds = (palette: AccentPalette, theme: "light" | "dark") => [
	...Object.values(themeSurfaces[theme]),
	palette[theme].tint,
];

const lowest = (color: string, on: readonly string[]) =>
	Math.min(...on.map((background) => contrastRatio(color, background)));

describe("mix", () => {
	it.each([
		["#000000", "#ffffff", 0, "#000000"],
		["#000000", "#ffffff", 1, "#ffffff"],
		["#000000", "#ffffff", 0.5, "#808080"],
		["#1d4ed8", "#ffffff", 0.25, "#567ae2"],
		["#1D4ED8", "#FFFFFF", 0.25, "#567ae2"],
	])("%s toward %s by %d is %s", (from, to, amount, expected) => {
		expect(mix(from, to, amount)).toBe(expected);
	});
});

describe("accentPalette", () => {
	it("keeps an accent that is readable as text in the light theme, and lightens it for the dark one", () => {
		const palette = accentPalette("#1D4ED8");

		expect(palette).toEqual({
			accent: "#1d4ed8",
			onAccent: "#ffffff",
			light: { tint: "#edf1fc", text: "#1d4ed8" },
			dark: { tint: "#0f2049", text: expect.any(String) },
		});
		const dark = (palette as AccentPalette).dark;
		expect(contrastRatio("#1d4ed8", themeSurfaces.dark.surf)).toBeLessThan(4.5);
		expect(dark.text).not.toBe("#1d4ed8");
		expect(
			lowest(dark.text, backgrounds(palette as AccentPalette, "dark")),
		).toBeGreaterThanOrEqual(4.5);
	});

	it("writes near-black on a light accent, and darkens it as text in the light theme", () => {
		const palette = accentPalette("#f59e0b") as AccentPalette;

		expect(palette.onAccent).toBe(nearBlack);
		expect(lowest("#f59e0b", backgrounds(palette, "light"))).toBeLessThan(4.5);
		expect(
			lowest(palette.light.text, backgrounds(palette, "light")),
		).toBeGreaterThanOrEqual(4.5);
		expect(palette.dark.text).toBe("#f59e0b");
	});

	it.each([
		"",
		"blue",
		"#1d4ed",
		"#1d4ed8ff",
		"1d4ed8",
	])("has no palette for %j: the default colors apply", (accent) => {
		expect(accentPalette(accent)).toBeUndefined();
	});

	// 16 values per channel: 4,096 accents across the whole space.
	const accents = Array.from({ length: 16 ** 3 }, (_, index) => {
		const channel = (shift: number) =>
			(((index >> shift) & 15) * 17).toString(16).padStart(2, "0");
		return `#${channel(8)}${channel(4)}${channel(0)}`;
	});

	it("makes text in the accent's color reach 4.5:1 on every surface and tint, in both themes, whatever the accent", () => {
		const failures = accents.flatMap((accent) => {
			const palette = accentPalette(accent) as AccentPalette;
			return (["light", "dark"] as const)
				.filter(
					(theme) =>
						lowest(palette[theme].text, backgrounds(palette, theme)) < 4.5,
				)
				.map((theme) => `${accent} (${theme})`);
		});
		expect(failures).toEqual([]);
	});

	it("changes the accent as text only when it needs to", () => {
		const changedNeedlessly = accents.filter((accent) => {
			const palette = accentPalette(accent) as AccentPalette;
			return (["light", "dark"] as const).some(
				(theme) =>
					lowest(accent, backgrounds(palette, theme)) >= 4.5 &&
					palette[theme].text !== accent,
			);
		});
		expect(changedNeedlessly).toEqual([]);
	});

	it("changes it no more than it needs to: one 5 % step less doesn't reach 4.5:1", () => {
		const overdone = accents.flatMap((accent) => {
			const palette = accentPalette(accent) as AccentPalette;
			return (["light", "dark"] as const).flatMap((theme) => {
				const toward = theme === "light" ? "#000000" : "#ffffff";
				const step = Array.from({ length: 21 }, (_, i) => i).find(
					(i) => mix(accent, toward, i / 20) === palette[theme].text,
				);
				if (step === undefined) return [`${accent} (${theme}): not a step`];
				const before = mix(accent, toward, (step - 1) / 20);
				return step > 0 && lowest(before, backgrounds(palette, theme)) >= 4.5
					? [`${accent} (${theme})`]
					: [];
			});
		});
		expect(overdone).toEqual([]);
	});

	it("writes on the accent in white or near-black, whichever contrasts more", () => {
		const worse = accents.filter((accent) => {
			const { onAccent } = accentPalette(accent) as AccentPalette;
			const other = onAccent === nearBlack ? "#ffffff" : nearBlack;
			return (
				![nearBlack, "#ffffff"].includes(onAccent) ||
				contrastRatio(onAccent, accent) < contrastRatio(other, accent)
			);
		});
		expect(worse).toEqual([]);
	});

	it("so reaches 4.5:1 on every accent the API accepts", () => {
		const accepted = accents.filter(hasReadableText);
		expect(accepted.length).toBeGreaterThan(3000);
		const unreadable = accepted.filter((accent) => {
			const { onAccent } = accentPalette(accent) as AccentPalette;
			return contrastRatio(onAccent, accent) < 4.5;
		});
		expect(unreadable).toEqual([]);
	});
});

describe("accentVariables", () => {
	it("gives the shell the palette as CSS variables", () => {
		const palette = accentPalette("#f59e0b") as AccentPalette;

		expect(accentVariables(palette)).toEqual({
			"--tenant-accent": "#f59e0b",
			"--tenant-on-accent": nearBlack,
			"--tenant-tint-light": palette.light.tint,
			"--tenant-text-light": palette.light.text,
			"--tenant-tint-dark": palette.dark.tint,
			"--tenant-text-dark": "#f59e0b",
		});
		expect(palette.light.tint).not.toBe(palette.dark.tint);
		expect(palette.light.text).not.toBe(palette.dark.text);
	});
});
