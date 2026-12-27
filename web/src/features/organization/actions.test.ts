import { describe, expect, it } from "vitest";
import { unit } from "#/test/org-chart";
import { destinations, positionDestinations } from "./actions";
import type { OrgUnitTree } from "./queries";

/**
 * head ─ network ─┬ petion ─ counter     other
 *      └ audit    └ delmas
 * The user may change the units of `managed`, and the top level or not.
 */
function chart(managed: string[], canManageTopLevel = false): OrgUnitTree {
	const at = (id: string, parentId: string | null) =>
		unit(id, parentId, id, { canManageStructure: managed.includes(id) });
	return {
		// Sorted by name, as the API sends them: a parent can come after its sub-units.
		items: [
			at("audit", "head"),
			at("counter", "petion"),
			at("delmas", "network"),
			at("head", null),
			at("network", "head"),
			at("other", null),
			at("petion", "network"),
		],
		canManageTopLevel,
	};
}
const all = [
	"audit",
	"counter",
	"delmas",
	"head",
	"network",
	"other",
	"petion",
];

function from(id: string, tree: OrgUnitTree) {
	const moved = tree.items.find((item) => item.id === id);
	if (!moved) throw new Error(`No unit ${id}`);
	const { unitIds, topLevel } = destinations(moved, tree);
	return [...(topLevel ? ["(top)"] : []), ...unitIds];
}

describe("destinations", () => {
	it("gives every unit but the unit, its sub-units and its parent", () => {
		expect(from("network", chart(all, true))).toEqual([
			"(top)",
			"audit",
			"other",
		]);
		expect(from("petion", chart(all, true))).toEqual([
			"(top)",
			"audit",
			"delmas",
			"head",
			"other",
		]);
	});

	it("leaves out the top level for a unit already there, and for who can't change it", () => {
		expect(from("other", chart(all, true))).toEqual(
			all.filter((id) => id !== "other"),
		);
		expect(from("counter", chart(all))).toEqual([
			"audit",
			"delmas",
			"head",
			"network",
			"other",
		]);
	});

	it("gives only the units that the user may change", () => {
		const branch = chart(["network", "petion", "counter"]);
		expect(from("counter", branch)).toEqual(["network"]);
	});

	it.each([
		["the unit", "petion", chart(["network", "delmas"], true)],
		["its parent", "petion", chart(["petion", "counter", "delmas"], true)],
		["the top level, where it is", "other", chart(all)],
	])("gives nothing without the permission on %s", (_, id, tree) => {
		expect(from(id, tree)).toEqual([]);
	});
});

describe("positionDestinations", () => {
	it("gives the units that the user may change, never the top level", () => {
		const { unitIds, topLevel } = positionDestinations(
			chart(["petion", "counter"], true),
		);
		expect([...unitIds]).toEqual(["counter", "petion"]);
		expect(topLevel).toBe(false);
	});
});
