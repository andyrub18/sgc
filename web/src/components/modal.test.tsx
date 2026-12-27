import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { type ReactNode, useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { overwriteGetLocale } from "#/paraglide/runtime";
import { itFollowsTheKeyboard } from "#/test/dialog";
import en from "../../messages/en.json";
import fr from "../../messages/fr.json";
import Modal from "./Modal";

/** A page with a button that opens `title`'s modal, whose content is `children`. */
function Page({ title, children }: { title: string; children: ReactNode }) {
	const [open, setOpen] = useState(false);
	return (
		<>
			<button type="button" onClick={() => setOpen(true)}>
				Open {title}
			</button>
			{open && (
				<Modal title={title} onClose={() => setOpen(false)}>
					{children}
				</Modal>
			)}
		</>
	);
}

const opener = (title: string) =>
	screen.getByRole("button", { name: `Open ${title}` });

/** As a click does in a browser, which focuses the button. */
function open(title: string) {
	opener(title).focus();
	fireEvent.click(opener(title));
}

afterEach(cleanup);

describe("Modal", () => {
	itFollowsTheKeyboard(async () => {
		render(
			<Page title="Unit">
				<input aria-label="Name" />
				<button type="button">Save</button>
			</Page>,
		);
		return opener("Unit");
	});

	it.each([
		["the chosen one", "B"],
		["the first one when none is chosen", undefined],
	])("stops once in a group of radio buttons, on %s", (_, chosen) => {
		render(
			<Page title="Unit">
				{["A", "B", "C"].map((option) => (
					<input
						key={option}
						type="radio"
						name="group"
						aria-label={option}
						defaultChecked={option === chosen}
					/>
				))}
			</Page>,
		);
		open("Unit");

		expect(document.activeElement).toBe(screen.getByLabelText(chosen ?? "A"));
		if (chosen === undefined) return;
		// The end of the dialog, though another button of the group follows.
		fireEvent.keyDown(screen.getByLabelText(chosen), { key: "Tab" });
		const close = screen.getByRole("button", { name: fr.c_close });
		expect(document.activeElement).toBe(close);
		fireEvent.keyDown(close, { key: "Tab", shiftKey: true });
		expect(document.activeElement).toBe(screen.getByLabelText(chosen));
	});

	it("starts on its content's first control", () => {
		render(
			<Page title="Unit">
				<p>Text</p>
				<input aria-label="Name" />
			</Page>,
		);
		open("Unit");

		expect(document.activeElement).toBe(screen.getByLabelText("Name"));
	});

	it("starts on its close button when its content has no control", () => {
		render(<Page title="Unit">Text</Page>);
		open("Unit");

		expect(document.activeElement).toBe(
			screen.getByRole("button", { name: fr.c_close }),
		);
	});

	it("leaves the focus in the field while its parent renders again", () => {
		const closed = vi.fn();
		function Form() {
			const [name, setName] = useState("");
			return (
				<Modal title="Unit" onClose={() => closed(name)}>
					<button type="button">First</button>
					<input
						aria-label="Name"
						value={name}
						onChange={(event) => setName(event.target.value)}
					/>
				</Modal>
			);
		}
		render(<Form />);
		const field = screen.getByLabelText("Name");
		field.focus();

		fireEvent.change(field, { target: { value: "Caisse" } });

		expect(document.activeElement).toBe(field);
		// Escape calls the last `onClose`, not the one of when the modal opened.
		fireEvent.keyDown(field, { key: "Escape" });
		expect(closed.mock.calls).toEqual([["Caisse"]]);
	});

	it("closes with its button and with a click outside, not inside", () => {
		render(<Page title="Unit">Text</Page>);

		open("Unit");
		fireEvent.click(screen.getByText("Text"));
		fireEvent.click(screen.getByRole("button", { name: fr.c_close }));
		expect(screen.queryByRole("dialog")).toBeNull();

		open("Unit");
		const backdrop = screen.getByRole("dialog").previousElementSibling;
		fireEvent.click(backdrop as Element);
		expect(screen.queryByRole("dialog")).toBeNull();
	});

	it("has its own name, and closes alone, when it opens over another", () => {
		render(
			<Page title="Unit">
				<Page title="Archive">Sure?</Page>
			</Page>,
		);
		open("Unit");
		open("Archive");
		const pressEscape = () =>
			fireEvent.keyDown(document.activeElement ?? document.body, {
				key: "Escape",
			});
		const dialogs = () =>
			["Unit", "Archive"].filter((name) =>
				screen.queryByRole("dialog", { name }),
			);
		expect(dialogs()).toEqual(["Unit", "Archive"]);

		pressEscape();
		expect(dialogs()).toEqual(["Unit"]);
		expect(document.activeElement).toBe(opener("Archive"));

		pressEscape();
		expect(dialogs()).toEqual([]);
		expect(document.activeElement).toBe(opener("Unit"));
	});

	it("names its close button in the page's language", () => {
		overwriteGetLocale(() => "en");
		try {
			render(<Page title="Unit">Text</Page>);
			open("Unit");
			screen.getByRole("button", { name: en.c_close });
		} finally {
			overwriteGetLocale(() => "fr");
		}
	});
});
