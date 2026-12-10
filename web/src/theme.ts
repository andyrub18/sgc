export type Theme = "light" | "dark";

// public/theme-init.js reads the same key before the app renders.
const storageKey = "sgc.theme";

/** The stored theme: light when none is stored or storage is unavailable. */
export function readStoredTheme(): Theme {
	try {
		return localStorage.getItem(storageKey) === "dark" ? "dark" : "light";
	} catch {
		return "light";
	}
}

export function storeTheme(theme: Theme): void {
	try {
		localStorage.setItem(storageKey, theme);
	} catch {
		// Storage unavailable: the theme still applies until the next load.
	}
}

export function applyTheme(theme: Theme): void {
	document.documentElement.classList.toggle("dark", theme === "dark");
}
