import { Assign, EndAssignment, WithdrawAssignment } from "./AssignmentDialogs";
import { actionTitle, type DialogProps, type OrgAction } from "./actions";
import {
	ArchivePosition,
	ChooseHead,
	CreatePosition,
	EditPosition,
} from "./PositionDialogs";
import { ArchiveUnit, CreateUnit, EditUnit, MoveUnit } from "./UnitDialogs";

/** The dialog of an action on the org chart. It loads when it opens: its forms are too heavy for the page (`docs/UI.md`). */
export default function OrgDialog({
	action,
	...rest
}: Omit<DialogProps, "title"> & { action: OrgAction }) {
	const props = { ...rest, title: actionTitle(action) };
	switch (action.kind) {
		case "createUnit":
			return <CreateUnit parent={action.parent} {...props} />;
		case "editUnit":
			return <EditUnit unit={action.unit} {...props} />;
		case "moveUnit":
			return <MoveUnit unit={action.unit} {...props} />;
		case "archiveUnit":
			return <ArchiveUnit unit={action.unit} {...props} />;
		case "createPosition":
			return <CreatePosition unit={action.unit} {...props} />;
		case "chooseHead":
			return <ChooseHead unit={action.unit} {...props} />;
		case "editPosition":
			return <EditPosition position={action.position} {...props} />;
		case "archivePosition":
			return <ArchivePosition position={action.position} {...props} />;
		case "assign":
			return <Assign position={action.position} {...props} />;
		case "endAssignment":
			return <EndAssignment holder={action.holder} {...props} />;
		case "withdrawAssignment":
			return <WithdrawAssignment holder={action.holder} {...props} />;
	}
}
