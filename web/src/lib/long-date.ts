import { m } from "#/paraglide/messages";
import type { Locale } from "#/paraglide/runtime";
import {
	type Day,
	dateOf,
	localDay,
	monthOf,
	weekdayOf,
	yearOf,
} from "./calendar";
import { formatTime } from "./format";

// Messages rather than `Intl`, which has no Haitian Creole in most browsers. Apart from `format.ts`, so that only the pages that write them load them.
const months = [
	m.date_month1,
	m.date_month2,
	m.date_month3,
	m.date_month4,
	m.date_month5,
	m.date_month6,
	m.date_month7,
	m.date_month8,
	m.date_month9,
	m.date_month10,
	m.date_month11,
	m.date_month12,
];

/** The days of the week, from Monday. */
export const weekdays = [
	m.date_weekday1,
	m.date_weekday2,
	m.date_weekday3,
	m.date_weekday4,
	m.date_weekday5,
	m.date_weekday6,
	m.date_weekday7,
];

/** A day's month and year: "janvier 2027". */
export function formatMonth(day: Day): string {
	return m.date_month({
		month: months[monthOf(day) - 1](),
		year: String(yearOf(day)),
	});
}

/** A day in words, which can't be mistaken for another: "mardi 12 janvier 2027". */
export function formatLongDay(day: Day): string {
	return m.date_day({
		weekday: weekdays[weekdayOf(day) - 1](),
		day: String(dateOf(day)),
		month: months[monthOf(day) - 1](),
		year: String(yearOf(day)),
	});
}

/** An instant in words, in the user's time zone, which it names: "mardi 12 janvier 2027 à 08:00 UTC−5". */
export function formatLongDateTime(iso: string, locale: Locale): string {
	return m.date_dayTime({
		date: formatLongDay(localDay(new Date(iso))),
		time: formatTime(iso, locale, true),
	});
}
