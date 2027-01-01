import { addDays, type Day, dayOf } from "#/lib/calendar";
import { toInstant } from "#/lib/date-time-input";
import { actionAreas, labelledActions } from "./actions";
import type { AuditEntriesParams } from "./queries";
import type { AuditShown } from "./shown";

/** The filter as the page's fields hold it. */
export type AuditFilter = {
	/** An action, or an area of them. */
	action: string | null;
	/** The first and the last day, both included, in the user's time zone. */
	from: Day | null;
	to: Day | null;
	/** Whether `to` comes before `from`: the field says so, and `to` doesn't count. */
	reversed: boolean;
};

function day(text: string | undefined): Day | null {
	// The years a date field takes (`parseDay`).
	const parts = text?.match(/^([12]\d{3})-(\d{2})-(\d{2})$/);
	return parts
		? dayOf(Number(parts[1]), Number(parts[2]), Number(parts[3]))
		: null;
}

const actionsOf = (action: string | null): readonly string[] | undefined =>
	actionAreas.find(({ area }) => area === action)?.actions ??
	labelledActions.filter((known) => known === action);

/** What the address asks for, without what isn't an action or a day: the fields show the filter that applies, and nothing else. */
export function auditFilter(shown: AuditShown): AuditFilter {
	const action = shown.action ?? null;
	const from = day(shown.from);
	const to = day(shown.to);
	return {
		action: actionsOf(action)?.length ? action : null,
		from,
		to,
		reversed: from !== null && to !== null && to < from,
	};
}

/** The filter, as the API takes it: the actions by their codes, and the days as the instants where the first starts and the last ends. */
export function filterParams({
	action,
	from,
	to,
	reversed,
}: AuditFilter): Pick<AuditEntriesParams, "action" | "from" | "to"> {
	return {
		...(action !== null && { action: [...(actionsOf(action) ?? [])] }),
		...(from !== null && { from: toInstant(from, "00:00") }),
		...(to !== null && !reversed && { to: toInstant(addDays(to, 1), "00:00") }),
	};
}
