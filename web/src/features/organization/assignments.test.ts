import { describe, expect, it } from "vitest";
import { incompleteDateTime } from "#/lib/date-time-input";
import { formatDateTime } from "#/lib/format";
import { assignmentDates } from "./assignment-dates";
import { primariesDuring } from "./assignments";
import type { UserAssignment } from "./queries";

const assignment = (
	id: string,
	state: UserAssignment["state"],
	startsAt: string,
	endsAt: string | null = null,
	kind: UserAssignment["kind"] = "primary",
): UserAssignment => ({
	id,
	position: { id: `p-${id}`, code: id, title: id },
	unit: { id: "pv", code: "PV", name: "Agence de Pétion-Ville" },
	kind,
	startsAt,
	endsAt,
	state,
});

/** The first of some months of 2027. */
const [january, february, april, may, june] = [1, 2, 4, 5, 6].map(
	(month) => `2027-0${month}-01T00:00:00Z`,
);

describe("primariesDuring", () => {
	const past = assignment("past", "past", january, february);
	const current = assignment("current", "current", february, may);
	const open = assignment("open", "current", february);
	const future = assignment("future", "future", may, june);
	const acting = assignment("acting", "current", january, null, "acting");

	it.each([
		// From now.
		["none", [], null, null, [], null],
		["an acting one", [acting], null, null, [], null],
		["one that has ended", [past], null, null, [], null],
		["the current one", [current, past], null, null, ["current"], "current"],
		["the current one, open", [open], null, null, ["open"], "open"],
		["a future one", [future], null, null, ["future"], null],
		["a future one, after the end", [future], null, may, [], null],
		[
			"the current one and a future one",
			[future, current],
			null,
			null,
			["future", "current"],
			null,
		],
		[
			"the same, in the other order",
			[current, future],
			null,
			null,
			["current", "future"],
			null,
		],
		[
			"the current one, before the future one",
			[future, current],
			null,
			april,
			["current"],
			"current",
		],
		// From a date.
		["the current one, later", [current], april, null, ["current"], "current"],
		["the current one, from its end", [current], may, null, [], null],
		["the open one, later", [open], june, null, ["open"], "open"],
		["the current one, from its start", [open], february, null, ["open"], null],
		[
			"the current one, from before it",
			[current],
			january,
			null,
			["current"],
			null,
		],
		["the current one, all before it", [current], january, february, [], null],
		["one that has ended, from before", [past], january, null, ["past"], null],
		[
			"the same, from inside",
			[past],
			"2027-01-15T00:00:00Z",
			null,
			["past"],
			null,
		],
		// What isn't a date yet doesn't count.
		[
			"half a start",
			[current],
			incompleteDateTime,
			null,
			["current"],
			"current",
		],
		["half an end", [future], null, incompleteDateTime, ["future"], null],
	] as const)("%s", (_, assignments, startsAt, endsAt, held, replaceable) => {
		const during = primariesDuring(assignments, startsAt, endsAt);

		expect(during.held.map(({ id }) => id)).toEqual(held);
		expect(during.replaceable?.id ?? null).toBe(replaceable);
	});
});

describe("assignmentDates", () => {
	const at = (iso: string) => formatDateTime(iso, "fr", "short");

	it.each([
		["since its start", january, null, false, `Depuis le ${at(january)}`],
		["from its start", may, null, true, `À partir du ${at(may)}`],
		["both", january, may, false, `Du ${at(january)} au ${at(may)}`],
		["both, to come", may, june, true, `Du ${at(may)} au ${at(june)}`],
	])("%s", (_, startsAt, endsAt, upcoming, text) => {
		expect(assignmentDates({ startsAt, endsAt }, upcoming)).toBe(text);
	});
});
