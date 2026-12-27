import { describe, expect, it } from "vitest";
import { ancestors, subtreeIds, visibleRows } from "./tree";

// As the API sends them: sorted by name, whatever their parents.
const items = [
	{ id: "agency", parentId: "network" },
	{ id: "audit", parentId: "head" },
	{ id: "head", parentId: null },
	{ id: "network", parentId: "head" },
	{ id: "branch", parentId: "network" },
	{ id: "other", parentId: null },
];
const none = new Set<string>();
const ids = (collapsed: ReadonlySet<string>) =>
	visibleRows(items, collapsed).map(({ item }) => item.id);

describe("visibleRows", () => {
	it("puts each item under its parent, siblings in the order given", () => {
		expect(ids(none)).toEqual([
			"head",
			"audit",
			"network",
			"agency",
			"branch",
			"other",
		]);
	});

	it("gives each row its level and its place among its siblings", () => {
		const rows = visibleRows(items, none).map((row) => [
			row.item.id,
			row.level,
			`${row.position}/${row.siblings}`,
			row.hasChildren,
		]);
		expect(rows).toEqual([
			["head", 1, "1/2", true],
			["audit", 2, "1/2", false],
			["network", 2, "2/2", true],
			["agency", 3, "1/2", false],
			["branch", 3, "2/2", false],
			["other", 1, "2/2", false],
		]);
	});

	it("leaves out everything under a collapsed item, at any depth", () => {
		expect(ids(new Set(["network"]))).toEqual([
			"head",
			"audit",
			"network",
			"other",
		]);
		expect(ids(new Set(["head"]))).toEqual(["head", "other"]);
	});

	it("shows an item whose parent isn't in the list at the top level", () => {
		const rows = visibleRows([{ id: "lost", parentId: "archived" }], none);
		expect(rows).toMatchObject([{ item: { id: "lost" }, level: 1 }]);
	});
});

describe("ancestors", () => {
	it("goes from the top to the parent", () => {
		expect(ancestors(items, "agency").map(({ id }) => id)).toEqual([
			"head",
			"network",
		]);
		expect(ancestors(items, "head")).toEqual([]);
		expect(ancestors(items, "unknown")).toEqual([]);
	});
});

describe("subtreeIds", () => {
	it.each([
		["head", ["head", "audit", "network", "agency", "branch"]],
		["network", ["network", "agency", "branch"]],
		["branch", ["branch"]],
		["unknown", ["unknown"]],
	])("%s: the item and all those under it, at any depth", (id, expected) => {
		expect([...subtreeIds(items, id)]).toEqual(expected);
	});
});
