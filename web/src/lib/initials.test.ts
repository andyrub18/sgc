import { describe, expect, it } from "vitest";
import { initials } from "./initials";

describe("initials", () => {
	it.each([
		["Marie Joseph", "MJ"],
		["marie joseph pierre", "MJ"],
		["Marie", "M"],
		["  Marie   Joseph  ", "MJ"],
		["admin@demo.test", "A"],
		["Élodie Ëtienne", "ÉË"],
		["𝒜da Lovelace", "𝒜L"],
		["", "?"],
		["   ", "?"],
	])("gives %j → %j", (name, expected) => {
		expect(initials(name)).toBe(expected);
	});
});
