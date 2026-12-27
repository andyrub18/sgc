import type { Locale } from "#/paraglide/runtime";
import type { Day } from "./calendar";
import type { DateOrder } from "./date-time-input";

const intlLocale: Record<Locale, string[]> = {
	fr: ["fr"],
	// Haitian Creole has no locale data in most browsers: Intl then falls back to Haiti's French, which writes dates and numbers alike.
	ht: ["ht", "fr-HT"],
	// British English writes the day first, as French and Creole do: the same numbers are the same date for everyone in an organization
	// (the project owner's decision, 2026-12-27).
	en: ["en-GB"],
};

/**
 * A date and time, in the user's time zone: numeric, so they read the same in every language.
 * With the seconds, as a log needs them, or with `short`, without: for a date that someone chose.
 */
export function formatDateTime(
	iso: string,
	locale: Locale,
	timeStyle: "medium" | "short" = "medium",
): string {
	return new Intl.DateTimeFormat(intlLocale[locale], {
		dateStyle: "short",
		timeStyle,
	}).format(new Date(iso));
}

const dayFormat = (locale: Locale) =>
	new Intl.DateTimeFormat(intlLocale[locale], {
		day: "2-digit",
		month: "2-digit",
		year: "numeric",
		// A day has no time zone (`Day`): it's read and written in the same one.
		timeZone: "UTC",
	});

/** A calendar day in numbers: "12/01/2027" for January 12, in every language. */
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
	return new Intl.DateTimeFormat(intlLocale[locale], {
		hour: "2-digit",
		minute: "2-digit",
		timeZoneName: zone ? "short" : undefined,
	}).format(new Date(iso));
}

/** A whole number, with the language's digit grouping. */
export function formatNumber(value: number, locale: Locale): string {
	return new Intl.NumberFormat(intlLocale[locale]).format(value);
}
