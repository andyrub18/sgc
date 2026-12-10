import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { ModeToggle } from "./mode-toggle";
import { ThemeProvider } from "./theme-provider";

const html = document.documentElement;

function renderToggle() {
	render(
		<ThemeProvider>
			<ModeToggle />
		</ThemeProvider>,
	);
}

describe("ThemeProvider", () => {
	beforeEach(() => {
		localStorage.clear();
		html.classList.remove("dark");
	});
	afterEach(cleanup);

	it("starts light when no theme is stored", () => {
		renderToggle();
		expect(html.classList.contains("dark")).toBe(false);
	});

	it("applies a stored dark theme", () => {
		localStorage.setItem("sgc.theme", "dark");
		renderToggle();
		expect(html.classList.contains("dark")).toBe(true);
	});

	it("treats an unknown stored value as light", () => {
		localStorage.setItem("sgc.theme", "purple");
		renderToggle();
		expect(html.classList.contains("dark")).toBe(false);

		fireEvent.click(screen.getByRole("button"));
		expect(html.classList.contains("dark")).toBe(true);
	});

	it("switches the theme and remembers the choice", () => {
		renderToggle();

		fireEvent.click(screen.getByRole("button"));
		expect(html.classList.contains("dark")).toBe(true);
		expect(localStorage.getItem("sgc.theme")).toBe("dark");

		fireEvent.click(screen.getByRole("button"));
		expect(html.classList.contains("dark")).toBe(false);
		expect(localStorage.getItem("sgc.theme")).toBe("light");
	});
});
