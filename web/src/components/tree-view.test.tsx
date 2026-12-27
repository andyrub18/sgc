import {
	act,
	cleanup,
	fireEvent,
	render,
	screen,
} from "@testing-library/react";
import { useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import TreeView from "./TreeView";

type Unit = { id: string; parentId: string | null; name: string };

const units: Unit[] = [
	{ id: "head", parentId: null, name: "Head office" },
	{ id: "audit", parentId: "head", name: "Audit" },
	{ id: "network", parentId: "head", name: "Network" },
	{ id: "delmas", parentId: "network", name: "Delmas" },
	{ id: "petion", parentId: "network", name: "Pétion" },
	{ id: "other", parentId: null, name: "Other" },
];

/** The tree between two buttons. It returns what each selection gave. */
function renderTree({
	items = units,
	initial = null,
}: {
	items?: Unit[];
	initial?: string | null;
} = {}) {
	const selected = vi.fn();
	function Page() {
		const [selectedId, setSelectedId] = useState(initial);
		return (
			<TreeView
				label="Org chart"
				items={items}
				selectedId={selectedId}
				onSelect={(unit) => {
					selected(unit.id);
					setSelectedId(unit.id);
				}}
			>
				{(unit) => unit.name}
			</TreeView>
		);
	}
	render(<Page />);
	return selected;
}

const row = (name: string) => screen.getByRole("treeitem", { name });
const focus = (name: string) => act(() => row(name).focus());
const names = () =>
	screen.getAllByRole("treeitem").map((item) => item.textContent);
const focused = () => document.activeElement?.textContent;
const tabStops = () =>
	screen
		.getAllByRole("treeitem")
		.filter((item) => item.tabIndex === 0)
		.map((item) => item.textContent);
/** Whether the browser would then act on the key itself. */
const press = (key: string, modifiers = {}) =>
	fireEvent.keyDown(document.activeElement ?? document.body, {
		key,
		...modifiers,
	});
/** The part of a row that opens and closes it with the mouse. */
const chevron = (name: string) =>
	row(name).querySelector('[aria-hidden="true"]') as Element;

afterEach(cleanup);

describe("TreeView", () => {
	it("shows the whole tree, open, and says each row's place", () => {
		renderTree();

		expect(screen.getByRole("tree", { name: "Org chart" })).toBeTruthy();
		expect(names()).toEqual([
			"Head office",
			"Audit",
			"Network",
			"Delmas",
			"Pétion",
			"Other",
		]);
		const place = (name: string) =>
			["level", "posinset", "setsize", "expanded"].map((attribute) =>
				row(name).getAttribute(`aria-${attribute}`),
			);
		expect(place("Head office")).toEqual(["1", "1", "2", "true"]);
		expect(place("Pétion")).toEqual(["3", "2", "2", null]);
	});

	it("moves with the up and down arrows, and stops at the ends", () => {
		renderTree();
		focus("Head office");

		press("ArrowUp");
		expect(focused()).toBe("Head office");
		press("ArrowDown");
		press("ArrowDown");
		press("ArrowDown");
		expect(focused()).toBe("Delmas");
		press("ArrowUp");
		expect(focused()).toBe("Network");
		focus("Other");
		press("ArrowDown");
		expect(focused()).toBe("Other");
	});

	it("goes to the first and last rows that show with Home and End", () => {
		renderTree();
		focus("Network");

		press("End");
		expect(focused()).toBe("Other");
		press("Home");
		expect(focused()).toBe("Head office");
	});

	it("closes an item with the left arrow, then goes to its parent", () => {
		renderTree();
		focus("Network");

		press("ArrowLeft");
		expect(names()).toEqual(["Head office", "Audit", "Network", "Other"]);
		expect(row("Network").getAttribute("aria-expanded")).toBe("false");
		expect(focused()).toBe("Network");

		press("ArrowLeft");
		expect(focused()).toBe("Head office");
	});

	it("opens an item with the right arrow, then goes to its first child", () => {
		renderTree();
		focus("Network");
		press("ArrowLeft");

		press("ArrowRight");
		expect(names()).toContain("Delmas");
		expect(focused()).toBe("Network");

		press("ArrowRight");
		expect(focused()).toBe("Delmas");
		press("ArrowRight");
		expect(focused()).toBe("Delmas");
	});

	it.each(["Enter", " "])("selects with %j, and not by moving", (key) => {
		const selected = renderTree();
		focus("Head office");

		press("ArrowDown");
		expect(selected).not.toHaveBeenCalled();
		press(key);

		expect(selected.mock.calls).toEqual([["audit"]]);
		expect(row("Audit").getAttribute("aria-selected")).toBe("true");
		expect(row("Network").getAttribute("aria-selected")).toBe("false");
	});

	it("keeps its keys from scrolling the page, and leaves the others to the browser", () => {
		renderTree();
		focus("Network");

		for (const key of ["ArrowDown", "ArrowUp", "Home", "End", " "]) {
			expect(press(key)).toBe(false);
		}
		focus("Network");
		expect(press("Tab")).toBe(true);
		// The browser's "back".
		expect(press("ArrowLeft", { altKey: true })).toBe(true);
		expect(names()).toContain("Delmas");
	});

	it("selects with a click, and opens and closes with the chevron alone", () => {
		const selected = renderTree();

		fireEvent.click(chevron("Network"));
		expect(names()).not.toContain("Delmas");
		fireEvent.click(chevron("Network"));
		expect(names()).toContain("Delmas");
		expect(selected).not.toHaveBeenCalled();

		fireEvent.click(row("Delmas"));
		expect(selected.mock.calls).toEqual([["delmas"]]);
	});

	describe("brings an item selected from elsewhere into view", () => {
		/** The rows brought into view, by name. */
		function trackScrolls() {
			const scrolled: (string | null)[] = [];
			vi.spyOn(Element.prototype, "scrollIntoView").mockImplementation(
				function (this: Element) {
					scrolled.push(this.textContent);
				},
			);
			return scrolled;
		}

		const tree = (selectedId: string | null, items = units) => (
			<TreeView
				label="Org chart"
				items={items}
				selectedId={selectedId}
				onSelect={() => {}}
			>
				{(unit) => unit.name}
			</TreeView>
		);

		afterEach(() => {
			vi.restoreAllMocks();
		});

		it("at first, and when it changes, not each time the tree does", () => {
			const scrolled = trackScrolls();
			const { rerender } = render(tree("delmas"));
			expect(scrolled).toEqual(["Delmas"]);

			rerender(tree("delmas", [...units]));
			expect(scrolled).toEqual(["Delmas"]);
			rerender(tree("audit"));
			rerender(tree(null));
			expect(scrolled).toEqual(["Delmas", "Audit"]);
		});

		it("under the items above it, which open", () => {
			const { rerender } = render(tree("audit"));
			fireEvent.click(chevron("Network"));
			fireEvent.click(chevron("Head office"));
			expect(names()).toEqual(["Head office", "Other"]);

			rerender(tree("delmas"));
			expect(names()).toContain("Delmas");

			// Closed again, it stays closed until the next selection.
			fireEvent.click(chevron("Head office"));
			rerender(tree("delmas", [...units]));
			expect(names()).toEqual(["Head office", "Other"]);
		});

		it("under its new parent, when the selected item moves", () => {
			const scrolled = trackScrolls();
			const { rerender } = render(tree("audit"));
			fireEvent.click(chevron("Network"));
			expect(names()).not.toContain("Delmas");

			rerender(
				tree(
					"audit",
					units.map((unit) =>
						unit.id === "audit" ? { ...unit, parentId: "network" } : unit,
					),
				),
			);

			expect(names()).toEqual([
				"Head office",
				"Network",
				"Audit",
				"Delmas",
				"Pétion",
				"Other",
			]);
			expect(scrolled).toEqual(["Audit", "Audit"]);
		});
	});

	describe("has one stop for Tab", () => {
		it("on the first row, when nothing is selected", () => {
			renderTree();
			expect(tabStops()).toEqual(["Head office"]);
		});

		it("on the selected row", () => {
			renderTree({ initial: "delmas" });
			expect(tabStops()).toEqual(["Delmas"]);
		});

		it("on the row last focused", () => {
			renderTree({ initial: "delmas" });
			focus("Audit");
			expect(tabStops()).toEqual(["Audit"]);
		});

		it("on the closed item that hides the row last focused", () => {
			renderTree();
			focus("Pétion");

			fireEvent.click(chevron("Network"));
			expect(tabStops()).toEqual(["Network"]);
			fireEvent.click(chevron("Head office"));
			expect(tabStops()).toEqual(["Head office"]);
		});

		it("on the first row, when the row last focused is gone", () => {
			renderTree({ items: units.slice(0, 1), initial: "delmas" });
			expect(tabStops()).toEqual(["Head office"]);
		});
	});
});
