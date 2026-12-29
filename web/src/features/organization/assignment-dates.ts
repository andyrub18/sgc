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
