import { type Day, dayOf } from "./calendar";

/**
 * What a date field holds while its date is half typed, or isn't one: no instant, and not empty either. The API reads an empty date as "now"
 * or "no end", which isn't what the user is writing. No schema of an instant accepts it.
 */
export const incompleteDateTime = "incomplete";

export type DateOrder = readonly ("day" | "month" | "year")[];

/**
 * The day typed, its numbers in the language's order: "12/01/2027", "12.1.2027", or "12012027", since a phone's number keys have no slash.
 * `null` when it isn't one. The year has its four digits: "12/01/20" may be the start of 2027.
 */
export function parseDay(text: string, order: DateOrder): Day | null {
	const digits = (part: DateOrder[number]) => (part === "year" ? 4 : 2);
	const typed = text.trim();
	const parts =
		typed.match(/^(\d+)[\s/.-]+(\d+)[\s/.-]+(\d+)$/) ??
		typed.match(
			new RegExp(`^${order.map((part) => `(\\d{${digits(part)}})`).join("")}$`),
		);
	if (parts === null) return null;
	const part = (name: DateOrder[number]) => parts[order.indexOf(name) + 1];
	if (!/^[12]\d{3}$/.test(part("year"))) return null;
	return dayOf(
		Number(part("year")),
		Number(part("month")),
		Number(part("day")),
	);
}

/** The time typed, as `HH:mm`: "8:30", "8h30", "0830", "8", or "8:30 PM". `null` when it isn't one. */
export function parseTime(text: string): string | null {
	const parts = text
		.trim()
		.match(/^(\d{1,2})(?:\s*[:h.]\s*(\d{2})?|(\d{2}))?\s*(?:([ap])\.?m\.?)?$/i);
	if (parts === null) return null;
	const [, hour, separated, joined, half] = parts;
	const minutes = Number(separated ?? joined ?? 0);
	let hours = Number(hour);
	if (half !== undefined) {
		if (hours < 1 || hours > 12) return null;
		hours = (hours % 12) + (half.toLowerCase() === "p" ? 12 : 0);
	}
	if (hours > 23 || minutes > 59) return null;
	return `${String(hours).padStart(2, "0")}:${String(minutes).padStart(2, "0")}`;
}

/**
 * The instant of a day and time of the user's time zone, in UTC. A time that the clocks skip is moved forward with them, and of a time
 * they repeat it's the first, as the API does for a file's days (`TimeZones.StartOfDay`).
 */
export function toInstant(day: Day, time: string): string {
	return new Date(`${day}T${time}`).toISOString();
}
