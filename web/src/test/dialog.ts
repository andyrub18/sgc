import { fireEvent, screen, waitFor } from "@testing-library/react";
import { expect, it } from "vitest";

/**
 * What the keyboard does in every modal dialog (`Dialog`; WCAG 2.2, 2.1.2 and 2.4.3): call it in the `describe` of each one.
 * `render` renders the dialog's page and returns the button that opens it. jsdom doesn't move the focus with Tab as a browser does:
 * these check the ends, where the dialog moves it itself.
 */
export function itFollowsTheKeyboard(render: () => Promise<HTMLElement>) {
	const open = async () => {
		const opener = await render();
		opener.focus();
		fireEvent.click(opener);
		const dialog = await screen.findByRole("dialog");
		const controls = [
			...dialog.querySelectorAll<HTMLElement>(
				"button:not([disabled]), input:not([disabled])",
			),
		];
		expect(controls.length).toBeGreaterThan(1);
		return { opener, dialog, first: controls[0], last: controls.at(-1) };
	};
	/** Whether the browser would then move the focus itself. */
	const tab = (shiftKey = false) =>
		fireEvent.keyDown(document.activeElement ?? document.body, {
			key: "Tab",
			shiftKey,
		});

	it("takes the focus when it opens", async () => {
		const { dialog } = await open();

		expect(dialog.contains(document.activeElement)).toBe(true);
		expect(document.activeElement).not.toBe(dialog);
	});

	it("goes from its last control to its first with Tab, and back with Shift+Tab", async () => {
		const { first, last } = await open();

		last?.focus();
		expect(tab()).toBe(false);
		expect(document.activeElement).toBe(first);
		expect(tab(true)).toBe(false);
		expect(document.activeElement).toBe(last);
	});

	it("leaves the moves between its controls to the browser", async () => {
		const { first, last } = await open();

		first.focus();
		expect(tab()).toBe(true);
		last?.focus();
		expect(tab(true)).toBe(true);
	});

	it("takes the focus back from outside", async () => {
		const { opener, first, last } = await open();

		opener.focus();
		tab();
		expect(document.activeElement).toBe(first);
		(document.activeElement as HTMLElement).blur();
		tab(true);
		expect(document.activeElement).toBe(last);
	});

	it("closes with Escape, and gives the focus back to what opened it", async () => {
		const { opener } = await open();

		fireEvent.keyDown(document.activeElement ?? document.body, {
			key: "Escape",
		});

		await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
		expect(document.activeElement).toBe(opener);
	});
}
