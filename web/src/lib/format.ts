import type { Locale } from "#/paraglide/runtime";
import type { Day } from "./calendar";
import type { DateOrder } from "./date-time-input";

// Haitian Creole has no locale data in most browsers: Intl then falls back to Haiti's French, which writes dates and numbers alike.
function intlLocales(locale: Locale): string[] {
	return locale === "ht" ? ["ht", "fr-HT"] : [locale];
}

/** A date and time, in the user's time zone: numeric, so they read the same in every language. */
export function formatDateTime(iso: string, locale: Locale): string {
	return new Intl.DateTimeFormat(intlLocales(locale), {
		dateStyle: "short",
		timeStyle: "medium",
	}).format(new Date(iso));
}

const dayFormat = (locale: Locale) =>
	new Intl.DateTimeFormat(intlLocales(locale), {
		day: "2-digit",
		month: "2-digit",
		year: "numeric",
		// A day has no time zone (`Day`): it's read and written in the same one.
		timeZone: "UTC",
	});

/** A calendar day in numbers: "12/01/2027" for January 12 in French and Creole. */
export function formatDay(day: Day, locale: Locale): string {
	return dayFormat(locale).format(new Date(day));
}

/** The order in which the language writes a day's numbers. */
export function dateOrder(locale: Locale): DateOrder {
	return dayFormat(locale)
		.formatToParts()
		.map(({ type }) => type)
		.filter((type) => type === "day" || type === "month" || type === "year");
}

/** An instant's time in the user's time zone, which `zone` names after it. */
export function formatTime(iso: string, locale: Locale, zone = false): string {
	return new Intl.DateTimeFormat(intlLocales(locale), {
		hour: "2-digit",
		minute: "2-digit",
		timeZoneName: zone ? "short" : undefined,
	}).format(new Date(iso));
}

/** A whole number, with the language's digit grouping. */
export function formatNumber(value: number, locale: Locale): string {
	return new Intl.NumberFormat(intlLocales(locale)).format(value);
}
