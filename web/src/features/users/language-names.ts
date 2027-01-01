import { m } from "#/paraglide/messages";

/** The names of SGC's languages, in the page's own. */
export const languageNames: Record<string, () => string> = {
	fr: m.users_languageFr,
	ht: m.users_languageHt,
	en: m.users_languageEn,
};
