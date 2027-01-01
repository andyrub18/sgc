import {
	act,
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
} from "@testing-library/react";
import { useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { Day } from "#/lib/calendar";
import fr from "../../messages/fr.json";
import DateField from "./DateField";

afterEach(cleanup);

/** A filter that ends with the field. Its value changes a moment after it's asked for, as an address does. */
function renderField(initial: Day | null = null, error?: string) {
	const changed = vi.fn();
	function Filter() {
		const [value, setValue] = useState(initial);
		return (
			<>
				<button type="button" onClick={() => setValue("2027-02-01")}>
					Elsewhere
				</button>
				<DateField
					id="from"
					label="From"
					error={error}
					value={value}
					onChange={(day) => {
						changed(day);
						setTimeout(() => setValue(day));
					}}
				/>
			</>
		);
	}
	render(<Filter />);
	return changed;
}

const box = () => screen.getByLabelText<HTMLInputElement>("From");
const type = (value: string) => fireEvent.change(box(), { target: { value } });
const elsewhere = () => screen.getByRole("button", { name: "Elsewhere" });
const leave = () => fireEvent.blur(box(), { relatedTarget: elsewhere() });
/** Once the value has followed. */
const settled = () =>
	act(() => new Promise((resolve) => setTimeout(resolve, 5)));
const description = () =>
	(box().getAttribute("aria-describedby") ?? "")
		.split(" ")
		.map((id) => document.getElementById(id)?.textContent);

describe("DateField", () => {
	it("shows its day in numbers and in words", () => {
		renderField("2027-01-12");

		expect(box().value).toBe("12/01/2027");
		expect(box().placeholder).toBe(fr.date_format);
		expect(description()).toEqual(["mardi 12 janvier 2027"]);
	});

	it("gives the day once it's typed whole, and never less", async () => {
		const changed = renderField();

		for (const typed of ["1", "1/2", "1/2/", "1/2/202"]) type(typed);
		expect(changed).not.toHaveBeenCalled();
		type("1/2/2027");
		// As typed, before the value follows and after.
		expect(box().value).toBe("1/2/2027");
		await settled();

		expect(changed.mock.calls).toEqual([["2027-02-01"]]);
		expect(box().value).toBe("1/2/2027");
		leave();
		expect(box().value).toBe("01/02/2027");
	});

	it("keeps its day while another is being typed over it", async () => {
		const changed = renderField("2027-01-12");

		type("13/01/202");
		await settled();
		expect(changed).not.toHaveBeenCalled();
		expect(box().value).toBe("13/01/202");

		type("13/01/2027");
		expect(changed.mock.calls).toEqual([["2027-01-13"]]);
	});

	it("gives null once it's empty", () => {
		const changed = renderField("2027-01-12");

		type("");

		expect(changed.mock.calls).toEqual([[null]]);
		expect(description()).toEqual([undefined]);
	});

	it.each([
		"12/01",
		"31/02/2027",
		"demain",
	])("says that %s isn't a day once the user leaves it, and keeps it to correct", async (typed) => {
		const changed = renderField("2027-01-12");

		type(typed);
		expect(box().getAttribute("aria-invalid")).toBe("false");
		leave();
		await settled();

		// Nothing shows the day before any more: it no longer counts.
		expect(changed.mock.calls).toEqual([[null]]);
		expect(box().value).toBe(typed);
		expect(box().getAttribute("aria-invalid")).toBe("true");
		expect(description()).toEqual([fr.err_validation_format]);

		type("12/01/2027");
		expect(box().getAttribute("aria-invalid")).toBe("false");
		expect(changed).toHaveBeenLastCalledWith("2027-01-12");
	});

	it("shows the day that it gets from elsewhere, over what was being typed", async () => {
		renderField("2027-01-12");
		type("13/01");

		fireEvent.click(elsewhere());

		await waitFor(() => expect(box().value).toBe("01/02/2027"));
	});

	it("gives the day chosen in the calendar, and the focus back to its button", () => {
		const changed = renderField("2027-01-12");
		const opener = screen.getByRole("button", {
			name: fr.date_open.replace("{label}", "From"),
		});
		fireEvent.click(opener);

		fireEvent.click(
			screen.getByRole("button", { name: "jeudi 14 janvier 2027" }),
		);

		expect(changed.mock.calls).toEqual([["2027-01-14"]]);
		expect(box().value).toBe("14/01/2027");
		expect(screen.queryByRole("grid")).toBeNull();
		expect(document.activeElement).toBe(opener);
	});

	it("shows the error it's given, while its own text is a day", () => {
		renderField("2027-01-12", "validation.range");

		expect(description()).toEqual([
			fr.err_validation_range,
			"mardi 12 janvier 2027",
		]);
	});
});
