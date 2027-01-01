import { Link } from "@tanstack/react-router";
import Badge from "#/components/Badge";
import Disclosure from "#/components/Disclosure";
import { rowLink } from "#/components/row-link";
import { formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import {
	AssignmentButtons,
	type OnAssignmentAction,
} from "./AssignmentsSection";
import { AssignmentTerms } from "./AssignmentTerms";
import type { HeldRole, HeldRoles } from "./held-roles";

type RolesProps = {
	/** Says what gives each role: a position, or the person's own assignment. */
	withSource?: boolean;
	/** Changes the end of one, or revokes it, for whoever may. Not of one that a position gives: that's done on the position, for all who hold it. */
	onAction?: OnAssignmentAction;
};

type AssignedRolesProps = RolesProps &
	HeldRoles & {
		/** What to say when there's none, now or later. */
		none: string;
	};

/** The roles of a user or a position, each with where it counts and its dates, and a link to its page. The past ones show on demand. */
export function AssignedRoles({
	held,
	past,
	none,
	withSource,
	onAction,
}: AssignedRolesProps) {
	return (
		<>
			{held.length > 0 ? (
				<Roles roles={held} withSource={withSource} onAction={onAction} />
			) : (
				<p className="text-sm text-muted">{none}</p>
			)}
			{past.length > 0 && (
				<Disclosure
					summary={m.users_pastRoles({
						count: formatNumber(past.length, getLocale()),
					})}
				>
					<Roles roles={past} withSource={withSource} />
				</Disclosure>
			)}
		</>
	);
}

function Roles({
	roles,
	withSource = false,
	onAction,
}: RolesProps & { roles: readonly HeldRole[] }) {
	return (
		<ul className="list-none divide-y divide-border rounded-xl border border-border bg-surf">
			{roles.map(({ assignment, position }) => (
				<li
					key={assignment.id}
					className="relative flex flex-wrap items-center gap-x-4 gap-y-2 px-4 py-3 text-sm text-text-col"
				>
					<div className="min-w-0 flex-1 basis-52">
						<div className="flex flex-wrap items-center gap-x-2 gap-y-1">
							<Link
								to="/roles/$roleId"
								params={{ roleId: assignment.role.id }}
								className={rowLink}
							>
								{assignment.role.name}
							</Link>
							{assignment.state === "future" && (
								<Badge>{m.organization_upcoming()}</Badge>
							)}
						</div>
						<AssignmentTerms assignment={assignment}>
							{withSource && (
								<p className="mt-0.5 wrap-anywhere text-xs text-muted">
									{position === null
										? m.roles_toPerson()
										: m.roles_toPosition({ position: position.title })}
								</p>
							)}
						</AssignmentTerms>
					</div>
					{onAction && position === null && (
						<AssignmentButtons
							assignment={assignment}
							name={assignment.role.name}
							onAction={onAction}
						/>
					)}
				</li>
			))}
		</ul>
	);
}
