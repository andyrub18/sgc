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
import {
	OrgUnitPicker,
	topLevelId,
} from "#/features/organization/OrgUnitPicker";
import { PositionPicker } from "#/features/organization/PositionPicker";
import { UserPicker } from "#/features/users/UserPicker";
import { json, problem, type SentRequest, stubFetch } from "#/test/fetch";
import { withQueryClient } from "#/test/query-client";
import fr from "../../messages/fr.json";
import Modal from "./Modal";
import type { PickerFieldProps, PickerOption } from "./Picker";

const users = (...names: string[]) => ({
	items: names.map((displayName, index) => ({
		id: `u${index}`,
		displayName,
		email: index === 0 ? "marie.joseph@demo.test" : null,
	})),
});
const positions = (count: number, nextCursor: string | null = null) => ({
	items: Array.from({ length: count }, (_, index) => ({
		id: `p${index}`,
		title: `Caissier ${index}`,
		code: `CAI-${index}`,
		unit: { id: "pv", code: "AG-PV", name: "Agence de Pétion-Ville" },
	})),
	nextCursor,
});
const units = {
	items: [
		{
			id: "pv",
			parentId: "res",
			code: "AG-PV",
			name: "Agence de Pétion-Ville",
		},
		{ id: "dg", parentId: null, code: "DG", name: "Direction générale" },
		{ id: "res", parentId: "dg", code: "RES", name: "Réseau d'agences" },
	],
};

type Respond = (sent: SentRequest) => Response | Promise<Response>;

/** A form in a dialog with a picker, whose choices go to `changed`. */
function renderPicker(
	Picker: (props: PickerFieldProps) => React.ReactNode,
	respond: Respond,
	initial: PickerOption | null = null,
) {
	const sent = stubFetch(respond);
	const changed = vi.fn();
	const submitted = vi.fn();
	const closed = vi.fn();
	const { wrapper } = withQueryClient();
	function Form() {
		const [value, setValue] = useState(initial);
		return (
			<Modal title="Assign" onClose={closed}>
				<form
					onSubmit={(event) => {
						event.preventDefault();
						submitted();
					}}
				>
					<Picker
						id="choice"
						label="Choice"
						value={value}
						onChange={(next) => {
							changed(next);
							setValue(next);
						}}
					/>
					<button type="submit">Save</button>
				</form>
			</Modal>
		);
	}
	render(<Form />, { wrapper });
	return { sent, changed, submitted, closed };
}

const field = () => screen.getByRole<HTMLInputElement>("combobox");
const type = (value: string) =>
	fireEvent.change(field(), { target: { value } });
/** Whether the browser would then act on the key itself. */
const press = (key: string) => fireEvent.keyDown(field(), { key });
const options = () =>
	screen.queryAllByRole("option").map((option) => option.textContent);
/** The option that the arrows reached, which a screen reader reads. */
const active = () =>
	document.getElementById(field().getAttribute("aria-activedescendant") ?? "")
		?.textContent;
const status = () => screen.getByRole("status").textContent;
const chosen = { id: "u9", label: "Jean Pierre" };

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
});

describe.each([
	{
		name: "UserPicker",
		Picker: UserPicker,
		found: users("Marie Joseph", "Marie Pierre"),
		none: { items: [] },
		request: "/api/v1/users/lookup?q=mari",
		expected: ["Marie Josephmarie.joseph@demo.test", "Marie Pierre"],
	},
	{
		name: "PositionPicker",
		Picker: PositionPicker,
		found: positions(1),
		none: { items: [], nextCursor: null },
		request: "/api/v1/organization/positions?pageSize=20&search=mari",
		expected: ["Caissier 0CAI-0 · Agence de Pétion-Ville"],
	},
	{
		name: "OrgUnitPicker",
		Picker: OrgUnitPicker,
		found: {
			items: [
				...units.items,
				{ id: "mari", parentId: "res", code: "AG-MA", name: "Marigot" },
			],
		},
		none: units,
		request: "/api/v1/organization/units",
		expected: ["MarigotAG-MA · Direction générale › Réseau d'agences"],
	},
])("$name", ({ Picker, found, none, request, expected }) => {
	it("says that it's searching, then lists what it found", async () => {
		let answer: (response: Response) => void = () => {};
		const { sent } = renderPicker(
			Picker,
			() =>
				new Promise((resolve) => {
					answer = resolve;
				}),
		);

		type("mari");
		expect(status()).toBe(fr.picker_loading);
		await waitFor(() =>
			expect(sent.map(({ path }) => path)).toEqual([request]),
		);
		answer(json(200, found));

		await waitFor(() => expect(options()).toEqual(expected));
		expect(status()).toBe(
			fr.picker_count.replace("{count}", String(expected.length)),
		);
		expect(field().getAttribute("aria-expanded")).toBe("true");
	});

	it("says that nothing matches", async () => {
		renderPicker(Picker, () => json(200, none));

		type("mari");

		await screen.findByText(fr.picker_empty);
		expect(options()).toEqual([]);
		expect(field().getAttribute("aria-expanded")).toBe("false");
	});

	it("shows why the search failed, and tries again", async () => {
		let failed = false;
		renderPicker(Picker, () => {
			if (failed) return json(200, found);
			failed = true;
			return problem(403, "authorization.permission_missing");
		});

		type("mari");
		const alert = await screen.findByRole("alert");
		expect(alert.textContent).toContain(
			fr.err_authorization_permission_missing,
		);
		const retry = screen.getByRole("button", { name: fr.c_retry });
		retry.focus();
		fireEvent.click(retry);

		// The button goes away: the focus doesn't go with it, nor the text.
		expect(document.activeElement).toBe(field());
		expect(field().value).toBe("mari");
		// Nor selected, or the next letter would replace it.
		expect(field().selectionStart).toBe("mari".length);
		await waitFor(() => expect(options()).toEqual(expected));
		expect(screen.queryByRole("alert")).toBeNull();
	});
});

describe("UserPicker", () => {
	it("asks for two letters before it searches", async () => {
		const { sent } = renderPicker(UserPicker, () => json(200, users("Marie")));

		fireEvent.click(field());
		expect(status()).toBe(fr.picker_minLength.replace("{count}", "2"));
		type(" m ");
		await new Promise((resolve) => setTimeout(resolve, 300));

		expect(status()).toBe(fr.picker_minLength.replace("{count}", "2"));
		expect(sent).toEqual([]);
	});

	it("says to type more when the lookup gives its 20 users", async () => {
		const names = Array.from({ length: 20 }, (_, index) => `Marie ${index}`);
		renderPicker(UserPicker, () => json(200, users(...names)));

		type("marie");

		await screen.findByText(fr.picker_more.replace("{count}", "20"));
	});
});

describe("PositionPicker", () => {
	it("lists the first positions before a search, and says when there are more", async () => {
		const { sent } = renderPicker(PositionPicker, () =>
			json(200, positions(20, "next")),
		);

		fireEvent.click(field());

		await screen.findByText(fr.picker_more.replace("{count}", "20"));
		expect(sent[0].path).toBe("/api/v1/organization/positions?pageSize=20");
	});
});

describe("OrgUnitPicker", () => {
	it("finds a unit by its code, or by words in any order, whatever the accents", async () => {
		const { sent } = renderPicker(OrgUnitPicker, () => json(200, units));
		const petion = [
			"Agence de Pétion-VilleAG-PV · Direction générale › Réseau d'agences",
		];

		type("ag-pv");
		await waitFor(() => expect(options()).toEqual(petion));
		type("petion agence");
		await waitFor(() => expect(status()).toBe(fr.picker_loading));
		await waitFor(() => expect(status()).not.toBe(fr.picker_loading));

		expect(options()).toEqual(petion);
		// The org chart loads once: the browser searches it.
		expect(sent).toHaveLength(1);
	});

	/** The picker of a unit's new parent. */
	const renderDestinations = (unitIds: string[], topLevel: boolean) =>
		renderPicker(
			(props) => (
				<OrgUnitPicker
					{...props}
					destinations={{ unitIds: new Set(unitIds), topLevel }}
				/>
			),
			() => json(200, units),
		);

	it("offers only the places where a unit can move, the top level first", async () => {
		const { changed } = renderDestinations(["pv"], true);
		// The path still names the units it leaves out.
		const petion =
			"Agence de Pétion-VilleAG-PV · Direction générale › Réseau d'agences";

		fireEvent.click(field());
		await waitFor(() =>
			expect(options()).toEqual([fr.organization_topLevel, petion]),
		);
		type("petion");
		await waitFor(() => expect(options()).toEqual([petion]));
		type("niveau");
		await waitFor(() => expect(options()).toEqual([fr.organization_topLevel]));
		fireEvent.click(screen.getByRole("option"));
		expect(changed).toHaveBeenLastCalledWith({
			id: topLevelId,
			label: fr.organization_topLevel,
		});
		expect(field().value).toBe(fr.organization_topLevel);
	});

	it("offers nothing when a unit can't move", async () => {
		renderDestinations([], false);

		fireEvent.click(field());
		await waitFor(() => expect(status()).toBe(fr.picker_empty));
		expect(options()).toEqual([]);
	});
});

describe("Picker", () => {
	/** The picker with two users found. */
	async function search(initial: PickerOption | null = null) {
		const picker = renderPicker(
			UserPicker,
			() => json(200, users("Marie Joseph", "Marie Pierre")),
			initial,
		);
		type("mari");
		await waitFor(() => expect(options()).toHaveLength(2));
		return picker;
	}

	it("goes through the list with the arrows, from one end to the other", async () => {
		await search();
		expect(active()).toBeUndefined();

		expect(press("ArrowDown")).toBe(false);
		expect(active()).toContain("Marie Joseph");
		press("ArrowDown");
		expect(active()).toContain("Marie Pierre");
		press("ArrowDown");
		expect(active()).toContain("Marie Joseph");
		press("ArrowUp");
		expect(active()).toContain("Marie Pierre");
		expect(document.activeElement).toBe(field());
	});

	it("keeps its list while the next search loads", async () => {
		const { sent } = renderPicker(UserPicker, ({ path }) =>
			path.endsWith("=mari")
				? json(200, users("Marie Joseph", "Marie Pierre"))
				: new Promise(() => {}),
		);
		type("mari");
		await waitFor(() => expect(options()).toHaveLength(2));

		type("marie");
		await waitFor(() => expect(sent).toHaveLength(2));

		expect(status()).toBe(fr.picker_loading);
		expect(options()).toHaveLength(2);
	});

	it("starts from the end with the up arrow", async () => {
		await search();

		press("ArrowUp");

		expect(active()).toContain("Marie Pierre");
	});

	it("chooses with Enter, which sends the form only once the list is closed", async () => {
		const { changed } = await search();

		// Nothing is active yet: Enter would send a form without the user it shows.
		expect(press("Enter")).toBe(false);
		expect(changed).not.toHaveBeenCalled();
		press("ArrowDown");
		expect(press("Enter")).toBe(false);

		expect(changed.mock.calls).toEqual([
			[{ id: "u0", label: "Marie Joseph", detail: "marie.joseph@demo.test" }],
		]);
		expect(field().value).toBe("Marie Joseph");
		expect(options()).toEqual([]);
		expect(press("Enter")).toBe(true);
	});

	it("chooses with a click, which leaves the focus in the field", async () => {
		const { changed } = await search();
		const option = screen.getByRole("option", { name: "Marie Pierre" });

		expect(fireEvent.mouseDown(option)).toBe(false);
		fireEvent.click(option);

		expect(changed.mock.calls[0][0]).toMatchObject({ id: "u1" });
		expect(field().value).toBe("Marie Pierre");
	});

	it("closes its list with Escape, and the dialog with the next one", async () => {
		const { closed } = await search();

		press("Escape");
		expect(options()).toEqual([]);
		expect(status()).toBe("");
		expect(closed).not.toHaveBeenCalled();

		press("Escape");
		expect(closed).toHaveBeenCalledOnce();
	});

	it("opens again with the down arrow", async () => {
		renderPicker(PositionPicker, () => json(200, positions(2)));

		press("ArrowDown");

		await waitFor(() => expect(options()).toHaveLength(2));
	});

	it("goes back to the choice's name when the user leaves without choosing", async () => {
		const { changed } = await search(chosen);
		expect(field().value).toBe("mari");

		fireEvent.blur(field(), {
			relatedTarget: screen.getByRole("button", { name: "Save" }),
		});

		expect(field().value).toBe("Jean Pierre");
		expect(options()).toEqual([]);
		expect(changed).not.toHaveBeenCalled();
	});

	it("leaves nothing in the field when the user leaves without a choice", async () => {
		await search();

		fireEvent.blur(field());

		expect(field().value).toBe("");
	});

	it("closes only once the click that leaves it is over, or it would move the button away", async () => {
		await search();
		act(() => field().focus());
		const save = screen.getByRole("button", { name: "Save" });

		fireEvent.mouseDown(save);
		act(() => save.focus());
		expect(options()).toHaveLength(2);
		fireEvent.mouseUp(save);
		fireEvent.click(save);
		expect(options()).toHaveLength(2);

		await waitFor(() => expect(options()).toEqual([]));
		expect(field().value).toBe("");
	});

	it("stays open for a click on its label, which gives it the focus back", async () => {
		await search();
		act(() => field().focus());
		const label = screen.getByText("Choice");

		fireEvent.mouseDown(label);
		act(() => field().blur());
		fireEvent.mouseUp(label);
		act(() => field().focus());
		await act(() => new Promise((resolve) => setTimeout(resolve)));

		expect(options()).toHaveLength(2);
	});

	it("stays open while the focus is on its own buttons", async () => {
		await search(chosen);

		fireEvent.blur(field(), {
			relatedTarget: screen.getByRole("button", { name: fr.picker_clear }),
		});

		expect(options()).toHaveLength(2);
	});

	it.each([
		[
			"the button",
			() =>
				fireEvent.click(screen.getByRole("button", { name: fr.picker_clear })),
		],
		["emptying the text", () => type("")],
	])("clears the choice with %s", (_, clear) => {
		const { changed } = renderPicker(
			UserPicker,
			() => json(200, users()),
			chosen,
		);
		field().focus();

		clear();

		expect(changed.mock.calls).toEqual([[null]]);
		expect(field().value).toBe("");
		expect(document.activeElement).toBe(field());
		expect(screen.queryByRole("button", { name: fr.picker_clear })).toBeNull();
	});

	it("selects the choice's name on focus, so that typing replaces it", () => {
		renderPicker(UserPicker, () => json(200, users()), chosen);

		act(() => {
			field().blur();
			field().focus();
		});

		expect([field().selectionStart, field().selectionEnd]).toEqual([
			0,
			chosen.label.length,
		]);
	});

	it("doesn't let Tab stop on its list", async () => {
		await search();

		// The attribute: jsdom's `tabIndex` is -1 without it too, but Chrome stops on a list that scrolls.
		expect(screen.getByRole("listbox").getAttribute("tabindex")).toBe("-1");
	});
});
