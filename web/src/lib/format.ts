import type { Locale } from "#/paraglide/runtime";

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

/** A whole number, with the language's digit grouping. */
export function formatNumber(value: number, locale: Locale): string {
	return new Intl.NumberFormat(intlLocales(locale)).format(value);
}
