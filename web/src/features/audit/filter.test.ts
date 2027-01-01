import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { auditFilter, filterParams } from "./filter";
import { type AuditShown, auditShown } from "./shown";

beforeEach(() => {
	vi.stubEnv("TZ", "America/Port-au-Prince");
});
afterEach(() => {
	vi.unstubAllEnvs();
});

const asked = (shown: AuditShown) => filterParams(auditFilter(shown));

describe("what the address asks the audit log for", () => {
	it("is an action and days, as texts", () => {
		expect(
			auditShown({ action: "access", from: "2026-12-01", to: "2026-12-31" }),
		).toEqual({ action: "access", from: "2026-12-01", to: "2026-12-31" });
	});

	it("leaves out what isn't a text, and what the page doesn't have", () => {
		expect(
			auditShown({ action: ["access"], from: 2026, to: "", page: "2" }),
		).toStrictEqual({ action: undefined, from: undefined, to: undefined });
	});
});

describe("the audit log's filter", () => {
	it("is empty without anything in the address", () => {
		expect(auditFilter({})).toEqual({
			action: null,
			from: null,
			to: null,
			reversed: false,
		});
		expect(asked({})).toEqual({});
	});

	it.each([
		["an action's name that isn't one", { action: "access.role" }],
		["a member that every object has", { action: "toString" }],
		["a day that doesn't exist", { from: "2026-02-30" }],
		["a day as no address writes it", { from: "01/12/2026" }],
		["an instant", { to: "2026-12-01T00:00:00Z" }],
		["a year that no date field takes", { to: "9999-12-31" }],
	])("leaves out %s", (_, shown) => {
		expect(asked(shown)).toEqual({});
	});

	it("takes both days whole, the same one too", () => {
		expect(asked({ from: "2026-12-10", to: "2026-12-10" })).toEqual({
			from: "2026-12-10T05:00:00.000Z",
			to: "2026-12-11T05:00:00.000Z",
		});
	});

	it("follows the clocks when they change", () => {
		// Haiti's clocks go forward on March 14, 2027, which has 23 hours.
		expect(asked({ from: "2027-03-14", to: "2027-03-14" })).toEqual({
			from: "2027-03-14T05:00:00.000Z",
			to: "2027-03-15T04:00:00.000Z",
		});
	});

	it("doesn't count a last day that comes before the first, and says so", () => {
		const shown = { from: "2026-12-10", to: "2026-12-09" };
		expect(auditFilter(shown)).toMatchObject({
			to: "2026-12-09",
			reversed: true,
		});
		expect(asked(shown)).toEqual({ from: "2026-12-10T05:00:00.000Z" });
	});
});
