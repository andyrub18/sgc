import {
	act,
	cleanup,
	fireEvent,
	render,
	screen,
	within,
} from "@testing-library/react";
import { useState } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { incompleteDateTime } from "#/lib/date-time-input";
import { overwriteGetLocale } from "#/paraglide/runtime";
import en from "../../messages/en.json";
import fr from "../../messages/fr.json";
import ht from "../../messages/ht.json";
import DateTimeField from "./DateTimeField";
import Modal from "./Modal";

beforeEach(() => {
	vi.stubEnv("TZ", "America/Port-au-Prince");
});
afterEach(() => {
	cleanup();
	vi.useRealTimers();
	vi.unstubAllEnvs();
	overwriteGetLocale(() => "fr");
});

/** 08:00 in Haiti, on Tuesday January 12, 2027. */
const january12 = "2027-01-12T13:00:00.000Z";

/** A dialog that ends with the field, whose changes go to `changed`. */
function renderField(initial: string | null = null, error?: string) {
	const changed = vi.fn();
	const closed = vi.fn();
	function Form() {
		const [value, setValue] = useState(initial);
		return (
			<Modal title="Assign" onClose={closed}>
				<button type="button" onClick={() => setValue(null)}>
					Reset
				</button>
				<DateTimeField
					id="start"
					label="Start"
					hint="Empty: now"
					error={error}
					value={value}
					onChange={(next) => {
						changed(next);
						setValue(next);
					}}
				/>
			</Modal>
		);
	}
	render(<Form />);
	return { changed, closed };
}

const dateBox = () => screen.getByLabelText<HTMLInputElement>("Start");
const timeBox = () =>
	screen.getByLabelText<HTMLInputElement>(
		fr.date_time.replace("{label}", "Start"),
	);
const type = (box: HTMLElement, value: string) =>
	fireEvent.change(box, { target: { value } });
const leave = () =>
	fireEvent.blur(dateBox(), {
		relatedTarget: screen.getByRole("button", { name: "Reset" }),
	});

/** What a screen reader reads after the field's name. */
const description = () =>
	(dateBox().getAttribute("aria-describedby") ?? "")
		.split(" ")
		.map((id) => document.getElementById(id)?.textContent);

describe("DateTimeField", () => {
	it("reads the date and time as SGC's language writes them, whatever the browser's", () => {
		const { changed } = renderField();
		expect(dateBox().placeholder).toBe("jj/mm/aaaa");

		type(dateBox(), "12/01/2027");
		type(timeBox(), "8h30");

		expect(changed).toHaveBeenLastCalledWith("2027-01-12T13:30:00.000Z");
	});

	it.each([
		["fr", "12/01/2027", "08:00", "mardi 12 janvier 2027 à 08:00 UTC−5"],
		["ht", "12/01/2027", "08:00", "madi 12 janvye 2027, 08:00 UTC−5"],
		[
			"en",
			"01/12/2027",
			"08:00 AM",
			"Tuesday, January 12, 2027 at 08:00 AM EST",
		],
	] as const)("writes the date in %s, in numbers and in words", (locale, date, time, words) => {
		overwriteGetLocale(() => locale);
		renderField(january12);

		expect(dateBox().value).toBe(date);
		const messages = { fr, ht, en }[locale];
		const box = screen.getByLabelText<HTMLInputElement>(
			messages.date_time.replace("{label}", "Start"),
		);
		expect(box.value.replace(/\s/g, " ")).toBe(time);
		expect(description().at(-1)?.replace(/\s/g, " ")).toBe(words);
	});

	it("starts a day without a time at midnight, and shows it on leaving", () => {
		const { changed } = renderField();

		type(dateBox(), "12012027");
		expect(changed.mock.calls).toEqual([["2027-01-12T05:00:00.000Z"]]);
		// Not while the user is typing.
		expect([dateBox().value, timeBox().value]).toEqual(["12012027", ""]);
		leave();

		expect([dateBox().value, timeBox().value]).toEqual(["12/01/2027", "00:00"]);
	});

	it.each([
		["half a date", "12/01", ""],
		["a day that doesn't exist", "31/02/2027", "08:00"],
		["a time alone", "", "08:00"],
		["half a time", "12/01/2027", "8:3"],
	])("says that %s isn't a date, and keeps it to correct", (_, date, time) => {
		const { changed } = renderField();

		type(dateBox(), date);
		type(timeBox(), time);
		leave();

		expect(changed).toHaveBeenLastCalledWith(incompleteDateTime);
		expect([dateBox().value, timeBox().value]).toEqual([date, time]);
	});

	it("gives null once both boxes are empty", () => {
		const { changed } = renderField(january12);

		type(dateBox(), "");
		expect(changed).toHaveBeenLastCalledWith(incompleteDateTime);
		type(timeBox(), " ");

		expect(changed).toHaveBeenLastCalledWith(null);
		expect(description()).toEqual(["Empty: now"]);
	});

	it("shows the value the form gives, over what was being typed", () => {
		renderField();
		type(dateBox(), "12/01");

		fireEvent.click(screen.getByRole("button", { name: "Reset" }));

		expect(dateBox().value).toBe("");
	});

	it("keeps the seconds of a date that the user only goes through", () => {
		const { changed } = renderField("2026-12-15T14:05:09.123Z");

		act(() => dateBox().focus());
		leave();

		expect(timeBox().value).toBe("09:05");
		expect(changed).not.toHaveBeenCalled();
	});

	it("shows its error, linked to both boxes", () => {
		renderField(incompleteDateTime, "validation.format");

		expect(dateBox().getAttribute("aria-invalid")).toBe("true");
		expect(timeBox().getAttribute("aria-invalid")).toBe("true");
		expect(description()).toEqual(["Empty: now", fr.err_validation_format]);
	});
});

describe("DateTimeField's calendar", () => {
	const opener = () =>
		screen.getByRole("button", {
			name: fr.date_open.replace("{label}", "Start"),
		});
	const openCalendar = () => {
		act(() => opener().focus());
		fireEvent.click(opener());
	};
	const grid = () => screen.queryByRole("grid");
	const selected = () =>
		[
			...screen.getByRole("grid").querySelectorAll('td[aria-selected="true"]'),
		].map((cell) => cell.textContent);
	const focused = () => document.activeElement?.getAttribute("aria-label");
	/** Whether the browser would then act on the key itself. */
	const press = (key: string, modifiers = {}) =>
		fireEvent.keyDown(document.activeElement ?? document.body, {
			key,
			...modifiers,
		});

	it("opens on the chosen day, with its month named", () => {
		renderField(january12);
		expect(opener().getAttribute("aria-expanded")).toBe("false");

		openCalendar();

		expect(opener().getAttribute("aria-expanded")).toBe("true");
		expect(screen.getByRole("grid", { name: "janvier 2027" })).toBeTruthy();
		expect(focused()).toBe("mardi 12 janvier 2027");
		expect(selected()).toEqual(["12"]);
	});

	it("opens on today without a date, and marks it", () => {
		vi.useFakeTimers({ now: new Date("2027-01-13T02:00:00Z") });
		renderField();

		openCalendar();

		expect(focused()).toBe("mardi 12 janvier 2027");
		expect(document.activeElement?.getAttribute("aria-current")).toBe("date");
		expect(selected()).toEqual([]);
	});

	it.each([
		["fr", "janvier 2027", "lundi"],
		["ht", "janvye 2027", "lendi"],
		["en", "January 2027", "Monday"],
	] as const)("names the month and the days in %s", (locale, month, monday) => {
		overwriteGetLocale(() => locale);
		renderField(january12);

		const messages = { fr, ht, en }[locale];
		fireEvent.click(
			screen.getByRole("button", {
				name: messages.date_open.replace("{label}", "Start"),
			}),
		);

		const headers = within(
			screen.getByRole("grid", { name: month }),
		).getAllByRole("columnheader");
		expect(headers).toHaveLength(7);
		expect(headers[0].textContent).toContain(monday);
	});

	it.each([
		["ArrowRight", {}, "mercredi 13 janvier 2027"],
		["ArrowLeft", {}, "lundi 11 janvier 2027"],
		["ArrowDown", {}, "mardi 19 janvier 2027"],
		["ArrowUp", {}, "mardi 5 janvier 2027"],
		["Home", {}, "lundi 11 janvier 2027"],
		["End", {}, "dimanche 17 janvier 2027"],
		["PageDown", {}, "vendredi 12 février 2027"],
		["PageUp", {}, "samedi 12 décembre 2026"],
		["PageDown", { shiftKey: true }, "mercredi 12 janvier 2028"],
		["PageUp", { shiftKey: true }, "lundi 12 janvier 2026"],
	])("moves with %s %j, and chooses nothing", (key, modifiers, day) => {
		const { changed } = renderField(january12);
		openCalendar();

		expect(press(key, modifiers)).toBe(false);

		expect(focused()).toBe(day);
		expect(changed).not.toHaveBeenCalled();
	});

	it("goes on into the next month with the arrows", () => {
		renderField(january12);
		openCalendar();

		press("ArrowDown");
		press("ArrowDown");
		press("ArrowDown");

		expect(focused()).toBe("mardi 2 février 2027");
		expect(screen.getByRole("grid", { name: "février 2027" })).toBeTruthy();
	});

	it("chooses a day, keeps the time, and gives the focus back to its button", () => {
		const { changed } = renderField(january12);
		openCalendar();

		fireEvent.click(
			screen.getByRole("button", { name: "jeudi 14 janvier 2027" }),
		);

		expect(changed.mock.calls).toEqual([["2027-01-14T13:00:00.000Z"]]);
		expect([dateBox().value, timeBox().value]).toEqual(["14/01/2027", "08:00"]);
		expect(grid()).toBeNull();
		expect(document.activeElement).toBe(opener());
	});

	it("changes its month with the buttons, which keep the focus", () => {
		renderField(january12);
		openCalendar();
		const next = screen.getByRole("button", { name: fr.date_nextMonth });

		fireEvent.click(next);
		expect(screen.getByRole("grid", { name: "février 2027" })).toBeTruthy();
		expect(document.activeElement).toBe(next);
		fireEvent.click(screen.getByRole("button", { name: fr.date_prevMonth }));
		fireEvent.click(screen.getByRole("button", { name: fr.date_prevMonth }));
		expect(screen.getByRole("grid", { name: "décembre 2026" })).toBeTruthy();
	});

	it("closes with Escape, and the dialog with the next one", () => {
		const { closed } = renderField(january12);
		openCalendar();

		press("Escape");
		expect(grid()).toBeNull();
		expect(document.activeElement).toBe(opener());
		expect(closed).not.toHaveBeenCalled();

		press("Escape");
		expect(closed).toHaveBeenCalledOnce();
	});

	it("closes with its button, and when the focus leaves the field", () => {
		renderField(january12);

		openCalendar();
		fireEvent.click(opener());
		expect(grid()).toBeNull();

		openCalendar();
		leave();
		expect(grid()).toBeNull();
	});

	it("has one stop for Tab among its days, the dialog's last control", () => {
		renderField(january12);
		openCalendar();
		const days = within(screen.getByRole("grid")).getAllByRole("button");
		expect(days.filter((day) => day.tabIndex === 0)).toEqual([
			document.activeElement,
		]);

		// The days after it are buttons too, which Tab doesn't reach: the dialog keeps the focus by going back to its first control.
		expect(press("Tab")).toBe(false);

		expect(document.activeElement).toBe(
			screen.getByRole("button", { name: fr.c_close }),
		);
	});
});
