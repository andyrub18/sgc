import { ancestors, subtreeIds } from "#/lib/tree";
import { m } from "#/paraglide/messages";
import type {
	OrgPosition,
	OrgUnit,
	OrgUnitTree,
	PositionHolder,
} from "./queries";

/** What shows next to the tree: a position, or a unit, or neither. It's also the page's address. A position goes with its unit. */
export type Place = {
	/** The unit's id. */
	unit?: string;
	/** The position's id. */
	position?: string;
};

/** What the user is about to do to the org chart. A unit created with no parent is a top-level one. */
export type OrgAction =
	| { kind: "createUnit"; parent: OrgUnit | null }
	| { kind: "editUnit" | "moveUnit" | "archiveUnit"; unit: OrgUnit }
	| { kind: "createPosition" | "chooseHead"; unit: OrgUnit }
	| {
			kind: "editPosition" | "archivePosition" | "assign";
			position: OrgPosition;
	  }
	| {
			kind: "endAssignment" | "withdrawAssignment";
			holder: PositionHolder;
	  };

/** What the dialog of an action takes. */
export type DialogProps = {
	title: string;
	tree: OrgUnitTree;
	onClose: () => void;
	/** It's done: shows this place, or stays where it is. */
	onDone: (place?: Place) => void;
};

/** The title of the action's dialog. */
export function actionTitle(action: OrgAction): string {
	switch (action.kind) {
		case "createUnit":
			return action.parent === null
				? m.organization_addTopLevel()
				: m.organization_addSubUnitTo({ unit: action.parent.name });
		case "editUnit":
			return m.organization_editTitle({ name: action.unit.name });
		case "moveUnit":
			return m.organization_moveUnit({ unit: action.unit.name });
		case "archiveUnit":
			return m.organization_archiveTitle({ name: action.unit.name });
		case "createPosition":
			return m.organization_addPositionTo({ unit: action.unit.name });
		case "chooseHead":
			return m.organization_headOf({ unit: action.unit.name });
		case "editPosition":
			return m.organization_editTitle({ name: action.position.title });
		case "archivePosition":
			return m.organization_archiveTitle({ name: action.position.title });
		case "assign":
			return m.organization_assignTo({ position: action.position.title });
		case "endAssignment":
			return m.organization_endOf({ name: action.holder.user.displayName });
		case "withdrawAssignment":
			return m.organization_withdrawOf({
				name: action.holder.user.displayName,
			});
	}
}

/** Where a unit can move: under these units, and to the top level or not. For a position: into these units. */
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

/** Where the user may put a position: the API asks for the permission on the unit it leaves, if any, and on the new one. */
export const positionDestinations = ({ items }: OrgUnitTree): Destinations => ({
	unitIds: new Set(
		items
			.filter(({ canManageStructure }) => canManageStructure)
			.map(({ id }) => id),
	),
	topLevel: false,
});
