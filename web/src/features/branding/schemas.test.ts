import { describe, expect, it } from "vitest";
import type { z } from "zod";
import { accentColorSchema, displayNameSchema } from "./schemas";

/** The first code a value gets, as the field shows it, or undefined when it's valid. */
function firstCode(schema: z.ZodType, value: string): string | undefined {
	const result = schema.safeParse(value);
	return result.success ? undefined : result.error.issues[0].message;
}

describe("displayNameSchema", () => {
	it.each([
		["Unibank", undefined],
		["  Unibank  ", undefined],
		["Un", undefined],
		["x".repeat(80), undefined],
		["", "validation.required"],
		["   ", "validation.required"],
		["U", "validation.length"],
		[" U ", "validation.length"],
		["x".repeat(81), "validation.length"],
		["Uni\u0000bank", "validation.format"],
		["Uni\nbank", "validation.format"],
		["Uni\u0085bank", "validation.format"],
		["Unibank\n", undefined],
	])("%j → %s", (name, code) => {
		expect(firstCode(displayNameSchema, name)).toBe(code);
	});
});

describe("accentColorSchema", () => {
	it.each([
		["#1d4ed8", undefined],
		["#1D4ED8", undefined],
		["#f59e0b", undefined],
		["", "validation.required"],
		["blue", "validation.format"],
		["#1d4ed", "validation.format"],
		["#777777", "tenancy.branding.accent_color_low_contrast"],
	])("%j → %s", (color, code) => {
		expect(firstCode(accentColorSchema, color)).toBe(code);
	});
});
