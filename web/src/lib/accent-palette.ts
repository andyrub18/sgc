// The colors the shell derives from the tenant's accent (G7). The API accepts an accent when white or near-black text on it
// reaches 4.5:1 (E2), which says nothing of the accent used as text on a surface: that text gets a color of its own here.

import type { Theme } from "#/theme";
import { contrastRatio, isHexColor, nearBlack } from "./contrast";

const white = "#ffffff";
const black = "#000000";

/** The surfaces of each theme, as `styles.css` sets them (a test checks that they agree): text in the accent's color sits on these. */
export const themeSurfaces = {
	light: {
		bg: "#eef2fa",
		surf: "#ffffff",
		surf2: "#f4f7fd",
		sidebar: "#ffffff",
	},
	dark: {
		bg: "#060b16",
		surf: "#0c1525",
		surf2: "#111e33",
		sidebar: "#080e1c",
	},
} as const satisfies Record<Theme, Record<string, string>>;

/** How much of the accent tints a theme's surface: the current page's link and the accent's badges sit on the tint. */
const tintAmount: Record<Theme, number> = { light: 0.08, dark: 0.2 };

/** `from` moved `amount` (0 to 1) of the way to `to`, channel by channel in sRGB, as CSS's `color-mix(in srgb, …)` does. */
export function mix(from: string, to: string, amount: number): string {
	const channel = (color: string, start: number) =>
		Number.parseInt(color.slice(start, start + 2), 16);
	return `#${[1, 3, 5]
		.map((start) => {
			const value = Math.round(
				channel(from, start) +
					(channel(to, start) - channel(from, start)) * amount,
			);
			return value.toString(16).padStart(2, "0");
		})
		.join("")}`;
}

// The accent, darkened toward black (light theme) or lightened toward white (dark theme) by steps of 5 %, until it reaches 4.5:1
// on every background. Black or white itself always does: the themes' surfaces and tints are light enough, or dark enough.
function readableOn(
	accent: string,
	backgrounds: readonly string[],
	toward: string,
): string {
	for (let step = 0; step < 20; step++) {
		const candidate = mix(accent, toward, step / 20);
		if (
			backgrounds.every(
				(background) => contrastRatio(candidate, background) >= 4.5,
			)
		) {
			return candidate;
		}
	}
	return toward;
}

export type AccentPalette = {
	/** The accent, in lowercase: the fill of primary buttons. */
	accent: string;
	/** Text on the accent: white or near-black, whichever contrasts more. */
	onAccent: string;
	/** Per theme: the tint of a surface, and the accent's color for text, icons and focus rings, 4.5:1 on the surfaces and the tint. */
	light: { tint: string; text: string };
	dark: { tint: string; text: string };
};

/** The shell's colors for an accent written #rrggbb, or `undefined` for anything else: the default colors of `styles.css` then apply. */
export function accentPalette(accent: string): AccentPalette | undefined {
	if (!isHexColor(accent)) return undefined;
	const color = accent.toLowerCase();
	const theme = (name: Theme, toward: string) => {
		const surfaces = themeSurfaces[name];
		const tint = mix(surfaces.surf, color, tintAmount[name]);
		return {
			tint,
			text: readableOn(color, [...Object.values(surfaces), tint], toward),
		};
	};
	return {
		accent: color,
		onAccent:
			contrastRatio(color, white) >= contrastRatio(color, nearBlack)
				? white
				: nearBlack,
		light: theme("light", black),
		dark: theme("dark", white),
	};
}

/** The palette as the CSS variables that `.tenant-accent` (`styles.css`) maps onto the theme's, per theme. */
export function accentVariables(
	palette: AccentPalette,
): Record<`--${string}`, string> {
	return {
		"--tenant-accent": palette.accent,
		"--tenant-on-accent": palette.onAccent,
		"--tenant-tint-light": palette.light.tint,
		"--tenant-text-light": palette.light.text,
		"--tenant-tint-dark": palette.dark.tint,
		"--tenant-text-dark": palette.dark.text,
	};
}
