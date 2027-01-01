import { UserPlus } from "lucide-react";
import { lazy, type ReactNode, useRef, useState } from "react";
import { flushSync } from "react-dom";
import Button from "#/components/Button";
import { LazyDialog } from "#/components/LazyDialog";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { m } from "#/paraglide/messages";
import {
	type AssignmentAction,
	assignmentActionTitle,
} from "./assignment-actions";
import type { RoleAssignment } from "./queries";

const AssignmentDialog = lazy(() => import("./AssignmentDialog"));

export type OnAssignmentAction = (action: AssignmentAction) => void;

type AssignmentsSectionProps = {
	/** The id of its title. */
	id: string;
	title: string;
	/** What its button gives: this role to someone, or a role to this person or position. No button without it. */
	assign?: Extract<AssignmentAction, { kind: "assignRole" | "assignTo" }>;
	/** The assignments. `onAction` opens the dialog of one, for whoever may change them. */
	children: (onAction: OnAssignmentAction | undefined) => ReactNode;
};

/** The assignments of a role, or of a person or a position, with what an administrator does to them: give a role, change an end, revoke. */
export function AssignmentsSection({
	id,
	title,
	assign,
	children,
}: AssignmentsSectionProps) {
	const canManage = can(useSignedInUser(), permissions.roleAssignmentsManage);
	const [action, setAction] = useState<AssignmentAction | null>(null);
	const titleRef = useRef<HTMLHeadingElement>(null);
	const close = () => {
		// The dialog gives the focus back to the button that opened it, unless it's gone with its row.
		flushSync(() => setAction(null));
		if (document.activeElement === document.body) titleRef.current?.focus();
	};
	const done = () => {
		close();
		// The row goes away, now or once the page has rendered the list again.
		if (action?.kind === "revoke") titleRef.current?.focus();
	};
	return (
		<section aria-labelledby={id} className="grid min-w-0 content-start gap-3">
			<div className="flex flex-wrap items-center justify-between gap-2">
				<h3
					ref={titleRef}
					id={id}
					tabIndex={-1}
					className="text-sm font-bold text-text-col outline-none"
				>
					{title}
				</h3>
				{canManage && assign && (
					<Button
						type="button"
						v="outline"
						className="min-h-11"
						icon={<UserPlus size={16} aria-hidden="true" />}
						onClick={() => setAction(assign)}
					>
						{assign.kind === "assignRole"
							? m.roles_assignThis()
							: m.roles_assign()}
					</Button>
				)}
			</div>
			{children(canManage ? setAction : undefined)}
			{action && (
				<LazyDialog
					title={assignmentActionTitle(action)}
					onClose={close}
					height="h-40"
				>
					<AssignmentDialog action={action} onClose={close} onDone={done} />
				</LazyDialog>
			)}
		</section>
	);
}

type AssignmentButtonsProps = {
	assignment: RoleAssignment;
	/** What the assignment's row says first. */
	name: string;
	onAction: OnAssignmentAction;
};

/** What an administrator does to a role assignment that hasn't ended: over the link that covers its row. */
export function AssignmentButtons({
	assignment,
	name,
	onAction,
}: AssignmentButtonsProps) {
	const button = (kind: "changeEnd" | "revoke", label: string) => {
		const action = { kind, assignment, name };
		return (
			<Button
				type="button"
				v="outline"
				className="min-h-11"
				// It starts with the button's text, for whoever says it aloud (WCAG 2.2, 2.5.3).
				aria-label={assignmentActionTitle(action)}
				onClick={() => onAction(action)}
			>
				{label}
			</Button>
		);
	};
	return (
		<div className="relative flex flex-wrap gap-2">
			{button("changeEnd", m.roles_changeEnd())}
			{button("revoke", m.roles_revoke())}
		</div>
	);
}
