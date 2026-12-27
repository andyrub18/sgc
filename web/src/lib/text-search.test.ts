import { describe, expect, it } from "vitest";
import { matchesSearch, searchText } from "./text-search";

describe("searchText", () => {
	it("keeps one line, with one space between words", () => {
		expect(searchText("  Marie\t Joseph\n")).toBe("Marie Joseph");
		expect(searchText(" \t ")).toBe("");
	});
});

describe("matchesSearch", () => {
	it.each([
		["part of a word", "peti"],
		["another case", "AGENCE"],
		["no accents", "petion"],
		["accents the text doesn't have", "agéncé"],
		["the words in another order", "ville agence"],
		["one word in each text", "agence pv"],
		["nothing", ""],
	])("finds %s", (_, search) => {
		expect(matchesSearch(search, "Agence de Pétion-Ville", "AG-PV")).toBe(true);
	});

	it("needs every word", () => {
		expect(matchesSearch("agence delmas", "Agence de Pétion-Ville")).toBe(
			false,
		);
	});

	it("reads œ as two letters, as the API's searches do", () => {
		expect(matchesSearch("oeuvres", "Œuvres sociales")).toBe(true);
		expect(matchesSearch("œuvres", "Oeuvres sociales")).toBe(true);
	});
});
