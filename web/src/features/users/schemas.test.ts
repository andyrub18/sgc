import { describe, expect, it } from "vitest";
import type { z } from "zod";
import { emailSchema, personNameSchema } from "./schemas";

/** The first code a value gets, as the field shows it, or undefined when it's valid. */
function firstCode(schema: z.ZodType, value: string): string | undefined {
	const result = schema.safeParse(value);
	return result.success ? undefined : result.error.issues[0].message;
}

// The API's own cases (`EmailAddressTests`), so that the form accepts what an invitation accepts.
describe("emailSchema", () => {
	it.each([
		"marie.joseph@demo.test",
		"Marie.Joseph@Demo.Test",
		" marie@demo.test ",
		"j+rh@banque.ht",
		"a@b.c",
		"o'neil@mail.example.org",
		"a!#$%&'*+-/=?^_`{|}~b@demo.test",
		"rose@société-œuvres.example",
		"rose@xn--socit-esab.example",
		"rose@a--b.example",
		`${"a".repeat(64)}@demo.test`,
		`rose@${"a".repeat(63)}.example`,
	])("takes %j", (value) => {
		expect(firstCode(emailSchema, value)).toBeUndefined();
	});

	it.each([
		["", "validation.required"],
		["  ", "validation.required"],
		[`marie@${`${"a".repeat(60)}.`.repeat(4)}example`, "validation.length"],
		["marie", "validation.format"],
		["@demo.test", "validation.format"],
		["marie@", "validation.format"],
		["marie@demo", "validation.format"],
		["marie@@demo.test", "validation.format"],
		["marie@joseph@demo.test", "validation.format"],
		["marie@demo..test", "validation.format"],
		["marie@.demo.test", "validation.format"],
		["marie@demo.test.", "validation.format"],
		["marie joseph@demo.test", "validation.format"],
		["Marie Joseph <marie@demo.test>", "validation.format"],
		["marie\u0000@demo.test", "validation.format"],
		[".marie@demo.test", "validation.format"],
		["marie.@demo.test", "validation.format"],
		["marie..joseph@demo.test", "validation.format"],
		["marie(rh)@demo.test", "validation.format"],
		["marie,joseph@demo.test", "validation.format"],
		["marie;joseph@demo.test", "validation.format"],
		['"marie"@demo.test', "validation.format"],
		["rosé@demo.test", "validation.format"],
		["marie@-demo.test", "validation.format"],
		["marie@demo-.test", "validation.format"],
		["marie@de_mo.test", "validation.format"],
		["marie@de!mo.test", "validation.format"],
		["marie@İdemo.test", "validation.format"],
		["marie@de×mo.test", "validation.format"],
		["marie@пример.test", "validation.format"],
		[`${"a".repeat(65)}@demo.test`, "validation.format"],
		[`rose@${"a".repeat(64)}.example`, "validation.format"],
	])("refuses %j: %s", (value, code) => {
		expect(firstCode(emailSchema, value)).toBe(code);
	});
});

describe("personNameSchema", () => {
	it.each([
		"Rose-Laure",
		"D'Haïti",
		"Jean, fils",
		" Marie ",
		"李",
		"x".repeat(100),
	])("takes %j", (value) => {
		expect(firstCode(personNameSchema, value)).toBeUndefined();
	});

	it.each([
		["", "validation.required"],
		["  ", "validation.required"],
		["x".repeat(101), "validation.length"],
		["Marie\nJoseph", "validation.format"],
		["Marie\u2028J", "validation.format"],
		...[...'<>&"$%!#?§;*~/\\|^=[]{}()'].map((character) => [
			`Marie${character}J`,
			"validation.format",
		]),
	])("refuses %j: %s", (value, code) => {
		expect(firstCode(personNameSchema, value)).toBe(code);
	});
});
