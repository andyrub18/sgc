import { Archive, MoveRight, Pencil, Plus } from "lucide-react";
import Button from "#/components/Button";
import { m } from "#/paraglide/messages";
import { destinations, type OrgAction } from "./actions";
import type { OrgUnit, OrgUnitTree } from "./queries";

type UnitActionsProps = {
	unit: OrgUnit;
	tree: OrgUnitTree;
	onAction: (action: OrgAction) => void;
};

/** What the user may do to a unit, as the API says it: nothing at all without the permission on it. */
export function UnitActions({ unit, tree, onAction }: UnitActionsProps) {
	if (!unit.canManageStructure) return null;
	const { unitIds, topLevel } = destinations(unit, tree);
	return (
		<div className="mt-4 flex flex-wrap gap-2">
			<Button
				v="outline"
				className="min-h-11"
				icon={<Plus size={16} aria-hidden="true" />}
				onClick={() => onAction({ kind: "createUnit", parent: unit })}
			>
				{m.organization_addSubUnit()}
			</Button>
			<Button
				v="outline"
				className="min-h-11"
				icon={<Pencil size={16} aria-hidden="true" />}
				onClick={() => onAction({ kind: "editUnit", unit })}
			>
				{m.c_edit()}
			</Button>
			{(unitIds.size > 0 || topLevel) && (
				<Button
					v="outline"
					className="min-h-11"
					icon={<MoveRight size={16} aria-hidden="true" />}
					onClick={() => onAction({ kind: "moveUnit", unit })}
				>
					{m.organization_move()}
				</Button>
			)}
			<Button
				v="outline"
				className="min-h-11"
				icon={<Archive size={16} aria-hidden="true" />}
				onClick={() => onAction({ kind: "archiveUnit", unit })}
			>
				{m.c_archive()}
			</Button>
		</div>
	);
}
