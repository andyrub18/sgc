import { describe, expect, it } from "vitest";
import { contrastRatio, hasReadableText, isHexColor } from "./contrast";

describe("contrastRatio", () => {
	it.each([
		["#000000", "#ffffff", 21],
		["#ffffff", "#ffffff", 1],
		// The values the API's tests check (AccentColorRuleTests).
		["#777777", "#ffffff", 4.48],
		["#777777", "#0f172a", 3.99],
		["#f59e0b", "#0f172a", 8.31],
		// Channels of 10 (0x0a) or less are on the luminance's linear segment, divided by 12.92.
		["#0a0a0a", "#ffffff", 19.8],
	])("of %s and %s is %d", (a, b, ratio) => {
		expect(contrastRatio(a, b)).toBeCloseTo(ratio, 2);
		expect(contrastRatio(b, a)).toBeCloseTo(ratio, 2);
	});

	it("reads either case", () => {
		expect(contrastRatio("#1D4ED8", "#ffffff")).toBe(
			contrastRatio("#1d4ed8", "#FFFFFF"),
		);
	});
});

describe("hasReadableText", () => {
	it.each([
		["#1d4ed8", true],
		["#f59e0b", true],
		["#0f172a", true],
		["#777777", false],
		// Just below 4.5 with white (4.48) and with near-black: refused.
		["#787878", false],
		// #767676 is the classic 4.54 with white: accepted.
		["#767676", true],
	])("%s → %s", (accent, readable) => {
		expect(hasReadableText(accent)).toBe(readable);
	});
});

describe("isHexColor", () => {
	it.each([
		["#1d4ed8", true],
		["#1D4ED8", true],
		["1d4ed8", false],
		["#1d4ed", false],
		["#1d4ed8a", false],
		["x#1d4ed8", false],
		["#1d4eg8", false],
		["", false],
	])("%j → %s", (value, expected) => {
		expect(isHexColor(value)).toBe(expected);
	});
});
