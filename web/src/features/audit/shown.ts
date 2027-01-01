/** Which entries the audit log shows, all of them when it's empty: an action or an area of them, from a day to another. It's also the page's address. */
export type AuditShown = { action?: string; from?: string; to?: string };

const text = (value: unknown) =>
	typeof value === "string" && value !== "" ? value : undefined;

/**
 * What the address asks the log for, as written: `auditFilter` (`filter.ts`) then leaves out what isn't an action or a day.
 * Its own module: a route reads its address in the first file that every page loads, and would bring the actions' names there too.
 */
export const auditShown = ({
	action,
	from,
	to,
}: Record<string, unknown>): AuditShown => ({
	action: text(action),
	from: text(from),
	to: text(to),
});
