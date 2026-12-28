import { incompleteDateTime } from "#/lib/date-time-input";
import { formatDateTime } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import type { UserAssignment } from "./queries";

/** From when to when an assignment gives its position. One that hasn't started yet is `upcoming`. */
export function assignmentDates(
	{ startsAt, endsAt }: Pick<UserAssignment, "startsAt" | "endsAt">,
	upcoming: boolean,
): string {
	const at = (iso: string) => formatDateTime(iso, getLocale(), "short");
	const start = at(startsAt);
	if (endsAt !== null) return m.organization_period({ start, end: at(endsAt) });
	return upcoming
		? m.organization_from({ start })
		: m.organization_since({ start });
}

/** What a form's date field holds, in milliseconds. `null` when it's empty, or half typed, which the form refuses later. */
const instant = (value: string | null) =>
	value === null || value === incompleteDateTime ? null : Date.parse(value);

export type HeldPrimaries = {
	/** The user's primary assignments during the period of the new one. The API refuses it while there's one. */
	held: UserAssignment[];
	/** The one that the new one can replace: the API then ends it at the new one's start. `null` when there's none, or more in the way. */
	replaceable: UserAssignment | null;
};

/**
 * What keeps a user from getting a new primary assignment from `startsAt`, or now with `null`, to `endsAt`, or with no end with `null`.
 * It can replace one that starts before it and hasn't ended (B4). What's now is what the API said (`state`): the browser's clock may be wrong.
 */
export function primariesDuring(
	assignments: readonly UserAssignment[],
	startsAt: string | null,
	endsAt: string | null,
): HeldPrimaries {
	const start = instant(startsAt);
	const end = instant(endsAt);
	const held = assignments.filter((other) => {
		if (other.kind !== "primary") return false;
		const over =
			start === null
				? other.state === "past"
				: other.endsAt !== null && Date.parse(other.endsAt) <= start;
		return !over && (end === null || Date.parse(other.startsAt) < end);
	});
	// Two that the new one could replace would overlap, which no user's primary assignments do.
	const [first] = held;
	const canReplace =
		held.length === 1 &&
		(start === null
			? first.state === "current"
			: first.state !== "past" && Date.parse(first.startsAt) < start);
	return { held, replaceable: canReplace ? first : null };
}
