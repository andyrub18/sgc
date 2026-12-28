import { describe, expect, it } from "vitest";
import {
	changesNothing,
	type ImportError,
	type InvitationsReport,
	isUnread,
	mergeReports,
	type OrgChartReport,
} from "./report";

const counts = { sha256: "", created: 0, updated: 0, unchanged: 3 };
const chart = (rest: Partial<OrgChartReport> = {}): OrgChartReport => ({
	saved: false,
	units: null,
	positions: null,
	people: null,
	errors: [],
	...rest,
});
const invitations = (
	rest: Partial<InvitationsReport> = {},
): InvitationsReport => ({
	toInvite: 0,
	alreadyUsers: 0,
	invited: 0,
	errors: [],
	...rest,
});
const people = { sha256: "", created: 2, unchanged: 0, toInvite: 2 };

const places = (errors: readonly ImportError[]) =>
	errors.map(({ file, line, column }) => `${file} ${line} ${column}`);

describe("the report of both dry runs", () => {
	it("shows once what both find in the people file", () => {
		const address = { line: 2, column: "email", code: "validation.format" };

		const { errors } = mergeReports(
			chart({ people, errors: [{ file: "people", ...address }] }),
			invitations({
				errors: [
					address,
					// The same cell, for another reason, and the same reason on another line.
					{ ...address, code: "validation.length" },
					{ ...address, line: 3 },
				],
			}),
		);

		expect(errors).toEqual([
			{ file: "people", ...address },
			{ file: "people", ...address, code: "validation.length" },
			{ file: "people", ...address, line: 3 },
		]);
	});

	it("keeps an error of another file at the same place", () => {
		const error = { line: 2, column: "code", code: "validation.required" };

		const { errors } = mergeReports(
			chart({
				errors: [
					{ file: "units", ...error },
					{ file: "positions", ...error },
				],
			}),
		);

		expect(errors).toHaveLength(2);
	});

	it("lists the errors by file, line and column, whichever dry run found them", () => {
		const code = "validation.required";
		const { errors } = mergeReports(
			chart({
				errors: [
					{ file: "people", line: 12, column: "position_code", code },
					{ file: "people", line: 2, column: "kind", code },
					{ file: "positions", line: 9, column: "unit_code", code },
					{ file: "units", line: 30, column: "name", code },
				],
			}),
			invitations({
				errors: [
					{ line: 12, column: "last_name", code },
					{ line: null, column: null, code },
					{ line: 2, column: "email", code },
				],
			}),
		);

		expect(places(errors)).toEqual([
			"units 30 name",
			"positions 9 unit_code",
			"people null null",
			"people 2 email",
			"people 2 kind",
			"people 12 last_name",
			"people 12 position_code",
		]);
	});

	it("counts the people to invite as the invitations do, or as the org chart does when nobody asked them", () => {
		expect(
			mergeReports(chart({ people }), invitations({ toInvite: 1 })).toInvite,
		).toBe(1);
		expect(mergeReports(chart({ people })).toInvite).toBe(2);
		expect(mergeReports(chart({ units: counts })).toInvite).toBe(0);
	});
});

describe("a report", () => {
	const report = (rest: Partial<OrgChartReport>) => mergeReports(chart(rest));

	it("is of files that couldn't be read when an error is about the CSV itself", () => {
		const error = { file: "units", line: 1, column: "code" } as const;

		expect(
			isUnread(report({ errors: [{ ...error, code: "csv.missing_column" }] })),
		).toBe(true);
		expect(
			isUnread(report({ errors: [{ ...error, code: "validation.required" }] })),
		).toBe(false);
	});

	it("changes nothing when each line is in the org chart already", () => {
		const nothing = {
			units: counts,
			positions: counts,
			people: { ...people, created: 0, toInvite: 0 },
		};

		expect(changesNothing(report(nothing))).toBe(true);
		expect(changesNothing(report({ units: counts }))).toBe(true);
		for (const change of [
			{ units: { ...counts, created: 1 } },
			{ positions: { ...counts, updated: 1 } },
			{ people: { ...nothing.people, created: 1 } },
			{ people: { ...nothing.people, toInvite: 1 } },
		]) {
			expect(changesNothing(report({ ...nothing, ...change }))).toBe(false);
		}
	});
});
