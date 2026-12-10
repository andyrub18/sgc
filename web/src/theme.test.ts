import { beforeEach, describe, expect, it } from "vitest";
import themeInit from "../public/theme-init.js?raw";
import { storeTheme } from "./theme";

// public/theme-init.js applies the theme before the app loads, so it must read what storeTheme writes.
function runThemeInit() {
	new Function(themeInit)();
}

describe("theme-init.js", () => {
	beforeEach(() => {
		localStorage.clear();
		document.documentElement.classList.remove("dark");
	});

	it("applies the dark theme the app stored", () => {
		storeTheme("dark");
		runThemeInit();
		expect(document.documentElement.classList.contains("dark")).toBe(true);
	});

	it("leaves the light theme alone", () => {
		storeTheme("light");
		runThemeInit();
		expect(document.documentElement.classList.contains("dark")).toBe(false);
	});
});
