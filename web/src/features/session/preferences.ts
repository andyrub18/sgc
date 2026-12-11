import { useEffect } from "react";
import { useTheme } from "#/components/theme-provider";
import { getLocale, isLocale, localizeUrl } from "#/paraglide/runtime";
import type { Theme } from "#/theme";
import type { CurrentUser } from "./queries";

// A user's language and theme are null until they pick one in the TopBar; until then the page's language and the browser's
// stored theme apply. Once picked, they follow the user from device to device.

/** This page in the language the user saved, when it's shown in another one. */
export function addressInSavedLanguage(
	user: CurrentUser,
	href = window.location.href,
): string | undefined {
	const saved = user.locale;
	if (!isLocale(saved) || saved === getLocale()) return undefined;
	return localizeUrl(href, { locale: saved }).href;
}

/** The theme the user saved, if any. */
export function savedTheme(user: CurrentUser | null): Theme | undefined {
	return user?.theme === "light" || user?.theme === "dark"
		? user.theme
		: undefined;
}

/** Shows the theme the user saved: on their first visit from this browser, after they pick one, or after they pick one elsewhere. */
export function useSavedTheme(user: CurrentUser | null): void {
	const { setTheme } = useTheme();
	const saved = savedTheme(user);

	useEffect(() => {
		if (saved !== undefined) setTheme(saved);
	}, [saved, setTheme]);
}
