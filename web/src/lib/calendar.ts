/** A calendar day, `YYYY-MM-DD`, in no time zone: days compare and sort as texts. */
export type Day = string;

const pad = (value: number, length = 2) => String(value).padStart(length, "0");

// Days are counted in UTC, where each has 24 hours: a clock change never skips or repeats one.
const utc = (day: Day) => new Date(`${day}T00:00:00Z`);
const toDay = (date: Date): Day => date.toISOString().slice(0, 10);

/** The day of these numbers, or `null` when there is none, such as February 30. The year has four digits. */
export function dayOf(year: number, month: number, date: number): Day | null {
	const day = `${pad(year, 4)}-${pad(month)}-${pad(date)}`;
	const found = utc(day);
	return !Number.isNaN(found.getTime()) && toDay(found) === day ? day : null;
}

export const yearOf = (day: Day) => Number(day.slice(0, 4));
/** From 1, for January, to 12. */
export const monthOf = (day: Day) => Number(day.slice(5, 7));
export const dateOf = (day: Day) => Number(day.slice(8));
/** From 1, for Monday, to 7. */
export const weekdayOf = (day: Day) => utc(day).getUTCDay() || 7;

export function addDays(day: Day, count: number): Day {
	const date = utc(day);
	date.setUTCDate(date.getUTCDate() + count);
	return toDay(date);
}

/** The same date `count` months later, or the month's last day when it's shorter: January 31 gives February 28. */
export function addMonths(day: Day, count: number): Day {
	const date = utc(`${day.slice(0, 8)}01`);
	date.setUTCMonth(date.getUTCMonth() + count);
	const lastDate = new Date(
		Date.UTC(date.getUTCFullYear(), date.getUTCMonth() + 1, 0),
	).getUTCDate();
	date.setUTCDate(Math.min(dateOf(day), lastDate));
	return toDay(date);
}

/** The weeks of the month of `day`, from Monday to Sunday, `null` for the days of the months around it. */
export function monthWeeks(day: Day): (Day | null)[][] {
	const first = `${day.slice(0, 8)}01`;
	const start = addDays(first, 1 - weekdayOf(first));
	const weeks: (Day | null)[][] = [];
	for (let monday = start; ; monday = addDays(monday, 7)) {
		const week = Array.from({ length: 7 }, (_, index) => {
			const date = addDays(monday, index);
			return monthOf(date) === monthOf(day) ? date : null;
		});
		if (week.every((date) => date === null)) return weeks;
		weeks.push(week);
	}
}

/** Today, in the user's time zone. */
export function today(): Day {
	return localDay(new Date());
}

/** The day of an instant, in the user's time zone. */
export function localDay(date: Date): Day {
	return `${pad(date.getFullYear(), 4)}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}
