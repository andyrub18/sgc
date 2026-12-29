import { describe, expect, it } from "vitest";
import type { z } from "zod";
import { lineSchema, optionalLineSchema } from "./line-schema";

/** Every code a value gets, in order: a field shows the first. */
function codes(schema: z.ZodType, value: string): string[] {
	const result = schema.safeParse(value);
	return result.success
		? []
		: result.error.issues.map(({ message }) => message);
}

describe.each([
	{ name: "lineSchema", schema: lineSchema(5) },
	{ name: "optionalLineSchema", schema: optionalLineSchema(5) },
])("$name", ({ schema }) => {
	it.each([
		["Lit", []],
		[" Écrit ", []],
		["x".repeat(6), ["validation.length"]],
		["a\nb", ["validation.format"]],
		["a\tb", ["validation.format"]],
		["abc\u0085d", ["validation.format"]],
		["abcde\nf", ["validation.length", "validation.format"]],
	])("%j → %j", (value, expected) => {
		expect(codes(schema, value)).toEqual(expected);
	});
});

it("only an optional line may be empty", () => {
	for (const empty of ["", "  "]) {
		expect(codes(lineSchema(5), empty)).toEqual(["validation.required"]);
		expect(codes(optionalLineSchema(5), empty)).toEqual([]);
	}
});
