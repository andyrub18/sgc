import { afterEach, describe, expect, it } from "vitest";
import { getLocale, overwriteGetLocale } from "#/paraglide/runtime";
import { factData } from "#/test/audit-facts";
import en from "../../../messages/en.json";
import fr from "../../../messages/fr.json";
import ht from "../../../messages/ht.json";
import { actionAreas, actionLabel, labelledActions } from "./actions";

const files: Record<string, Record<string, string>> = { fr, ht, en };
const keyOf = (action: string) => `audit_action_${action.replaceAll(".", "_")}`;

const language = getLocale;
afterEach(() => overwriteGetLocale(language));

describe("the actions' names", () => {
	it("are those of the messages, which a .NET test compares with the audited events", () => {
		const keys = Object.keys(fr).filter((key) => /^audit_action_/.test(key));
		expect(keys).toEqual(labelledActions.map(keyOf));
	});

	it.each([
		"fr",
		"ht",
		"en",
	] as const)("are each action's own, in %s", (locale) => {
		overwriteGetLocale(() => locale);
		const names = labelledActions.map(actionLabel);

		expect(names).toEqual(
			labelledActions.map((action) => files[locale][keyOf(action)]),
		);
		expect(new Set(names).size).toBe(names.length);
	});

	it("leave an action that this page doesn't know under its code", () => {
		expect(actionLabel("documents.review.reminded")).toBe(
			"documents.review.reminded",
		);
	});
});

describe("the filter's areas", () => {
	it("have every action, each in one", () => {
		expect(actionAreas.flatMap(({ actions }) => actions).sort()).toEqual(
			[...labelledActions].sort(),
		);
	});

	it("are each small enough for one request to ask for", () => {
		// `ListAuditEntries.MaxActions`.
		for (const { area, actions } of actionAreas) {
			expect(actions.length, area).toBeLessThanOrEqual(20);
		}
	});
});

describe("the tests' sample entries", () => {
	it("have one of each action, so that no action goes without its details tested", () => {
		expect(Object.keys(factData).sort()).toEqual([...labelledActions].sort());
	});
});
