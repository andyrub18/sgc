import { m } from "#/paraglide/messages";
import type { Role, RoleAssignment } from "./queries";

/** Who a role is given to, from their page: a user, or a position, whose unit is the one that the dialog suggests. */
export type Recipient = { id: string; name: string } & (
	| { type: "user" }
	| { type: "position"; unit: { id: string; name: string } }
);

/** What the user is about to do to a role assignment. A new one starts from the role, or from who gets it. */
export type AssignmentAction =
	| { kind: "assignRole"; role: Role }
	| { kind: "assignTo"; recipient: Recipient }
	| {
			kind: "changeEnd" | "revoke";
			assignment: RoleAssignment;
			/** What its row says first: the role on a person's page, who has it on the role's. */
			name: string;
	  };

/** The title of the action's dialog, and what a screen reader reads on the button of a row. */
export function assignmentActionTitle(action: AssignmentAction): string {
	switch (action.kind) {
		case "assignRole":
			return m.roles_assignRole({ role: action.role.name });
		case "assignTo":
			return m.roles_assignTo({ name: action.recipient.name });
		case "changeEnd":
			return m.roles_changeEndOf({ name: action.name });
		case "revoke":
			return m.roles_revokeOf({ name: action.name });
	}
}
