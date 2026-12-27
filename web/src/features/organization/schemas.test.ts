import { describe, expect, it } from "vitest";
import type { z } from "zod";
import {
	codeSchema,
	positionTitleSchema,
	unitNameSchema,
	unitTypeSchema,
} from "./schemas";

/** The first code a value gets, as the field shows it, or undefined when it's valid. */
function firstCode(schema: z.ZodType, value: string): string | undefined {
	const result = schema.safeParse(value);
	return result.success ? undefined : result.error.issues[0].message;
}

describe("codeSchema", () => {
	it.each([
		["AG-PV_01", undefined],
		[" ag-pv ", undefined],
		["x".repeat(32), undefined],
		["", "validation.required"],
		["  ", "validation.required"],
		["x".repeat(33), "validation.length"],
		["AG PV", "validation.format"],
		["RÉS", "validation.format"],
		["AG.PV", "validation.format"],
		["٣", "validation.format"],
		["A\nB", "validation.format"],
	])("%j → %s", (value, code) => {
		expect(firstCode(codeSchema, value)).toBe(code);
	});
});

describe.each([
	{ name: "unitNameSchema", schema: unitNameSchema, max: 150 },
	{ name: "unitTypeSchema", schema: unitTypeSchema, max: 50 },
	{ name: "positionTitleSchema", schema: positionTitleSchema, max: 150 },
])("$name", ({ schema, max }) => {
	it("takes a line of text, without the spaces around it", () => {
		expect(firstCode(schema, "Réseau d'agences")).toBeUndefined();
		expect(firstCode(schema, ` ${"x".repeat(max)} `)).toBeUndefined();
	});

	it.each([
		["", "validation.required"],
		["   ", "validation.required"],
		["x".repeat(max + 1), "validation.length"],
		["Réseau\nd'agences", "validation.format"],
		["Réseau\u0000", "validation.format"],
	])("%j → %s", (value, code) => {
		expect(firstCode(schema, value)).toBe(code);
	});
});
