import { ancestors, subtreeIds } from "#/lib/tree";
import { m } from "#/paraglide/messages";
import type { OrgUnit, OrgUnitTree } from "./queries";

/** What the user is about to do to the org chart. A unit created with no parent is a top-level one. */
export type UnitAction =
	| { kind: "create"; parent: OrgUnit | null }
	| { kind: "edit" | "move" | "archive"; unit: OrgUnit };

/** The title of the action's dialog. */
export function actionTitle(action: UnitAction): string {
	switch (action.kind) {
		case "create":
			return action.parent === null
				? m.organization_addTopLevel()
				: m.organization_addSubUnitTo({ unit: action.parent.name });
		case "edit":
			return m.organization_editUnit({ unit: action.unit.name });
		case "move":
			return m.organization_moveUnit({ unit: action.unit.name });
		case "archive":
			return m.organization_archiveUnit({ unit: action.unit.name });
	}
}

/** Where a unit can move: under these units, and to the top level or not. */
export type Destinations = { unitIds: ReadonlySet<string>; topLevel: boolean };

/**
 * Where the user may move `unit`: nowhere, perhaps. The API asks for the permission on the unit, on the parent it leaves and on the new one,
 * the top level being a place like any other (`canManageTopLevel`). A unit doesn't go under itself or its sub-units.
 * The API also keeps the tree within its 20 levels, and says so itself.
 */
export function destinations(
	unit: OrgUnit,
	{ items, canManageTopLevel }: OrgUnitTree,
): Destinations {
	const parent = ancestors(items, unit.id).at(-1);
	const mayLeave =
		unit.canManageStructure &&
		(parent?.canManageStructure ?? canManageTopLevel);
	if (!mayLeave) return { unitIds: new Set(), topLevel: false };

	const itself = subtreeIds(items, unit.id);
	const under = items.filter(
		({ id, canManageStructure }) =>
			canManageStructure && id !== unit.parentId && !itself.has(id),
	);
	return {
		unitIds: new Set(under.map(({ id }) => id)),
		topLevel: canManageTopLevel && unit.parentId !== null,
	};
}
