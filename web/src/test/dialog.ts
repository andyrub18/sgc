import {
	act,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { expect, it } from "vitest";
import fr from "../../messages/fr.json";

/**
 * Opens the dialog of the button `name`, and waits for its form, which loads the first time, and for the dialog to take the focus:
 * it does so just after it shows, which a slow machine lets a test see. As a click does in a browser, it focuses the button.
 */
export async function openDialog(name: string): Promise<HTMLElement> {
	const [opener] = screen.getAllByRole("button", { name });
	act(() => opener.focus());
	fireEvent.click(opener);
	await screen.findByRole("button", { name: fr.c_cancel }, { timeout: 5000 });
	await waitFor(() =>
		expect(screen.getByRole("dialog").contains(document.activeElement)).toBe(
			true,
		),
	);
	return opener;
}

/** Clicks the dialog's button `name`. */
export const submit = (name: string) =>
	fireEvent.click(
		within(screen.getByRole("dialog")).getByRole("button", { name }),
	);

export const dialogClosed = () =>
	waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());

export const field = (label: string) =>
	screen.getByLabelText<HTMLInputElement>(label);
export const type = (label: string, value: string) =>
	fireEvent.change(field(label), { target: { value } });

/** The picker `label`. Its open list has the same label, so `field` finds both. */
export const picker = (label: string) =>
	screen.getByRole<HTMLInputElement>("combobox", { name: label });
/** Chooses in the picker `label` the first option whose text starts with `option`. */
export async function choose(label: string, option: string) {
	fireEvent.click(picker(label));
	fireEvent.click(
		await screen.findByRole("option", { name: new RegExp(`^${option}`) }),
	);
}

/** What a screen reader reads after the name of a field or a dialog. */
export const description = (element: HTMLElement) =>
	(element.getAttribute("aria-describedby") ?? "")
		.split(" ")
		.map((id) => document.getElementById(id)?.textContent);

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
		// One that opens after the click, once the router has asked whether to leave, takes the focus just after it shows.
		await waitFor(() =>
			expect(dialog.contains(document.activeElement)).toBe(true),
		);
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

	it("isn't answered by an Enter held since it opened", async () => {
		await open();
		const enter = (repeat: boolean) =>
			fireEvent.keyDown(document.activeElement ?? document.body, {
				key: "Enter",
				repeat,
			});

		expect(enter(true)).toBe(false);
		expect(enter(false)).toBe(true);
	});

	it("closes with Escape, and gives the focus back to what opened it", async () => {
		const { opener } = await open();

		fireEvent.keyDown(document.activeElement ?? document.body, {
			key: "Escape",
		});

		await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
		// Given back just after the dialog is gone, when the router closes it.
		await waitFor(() => expect(document.activeElement).toBe(opener));
	});
}
