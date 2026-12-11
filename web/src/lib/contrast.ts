// WCAG 2.2's contrast between two sRGB colors written #rrggbb, as the API checks an accent color (AccentColorRule, E2).

const hexColor = /^#[0-9a-fA-F]{6}$/;

/** Whether `value` is a color written #rrggbb, in either case. */
export function isHexColor(value: string): boolean {
	return hexColor.test(value);
}

// The relative luminance of success criterion 1.4.3.
function luminance(color: string): number {
	const channel = (start: number) => {
		const value = Number.parseInt(color.slice(start, start + 2), 16) / 255;
		return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
	};
	return 0.2126 * channel(1) + 0.7152 * channel(3) + 0.0722 * channel(5);
}

/** The contrast ratio of two colors written #rrggbb, from 1 to 21. */
export function contrastRatio(first: string, second: string): number {
	const a = luminance(first);
	const b = luminance(second);
	return (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
}

/** The near-black text of the light theme (`--text`), which the API also accepts on an accent. */
export const nearBlack = "#0f172a";

/** Whether white or near-black text on `accent` reaches 4.5:1, the API's rule for an accent color. */
export function hasReadableText(accent: string): boolean {
	return (
		Math.max(
			contrastRatio(accent, "#ffffff"),
			contrastRatio(accent, nearBlack),
		) >= 4.5
	);
}
