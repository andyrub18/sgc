import { Link } from "@tanstack/react-router";
import Badge from "#/components/Badge";
import Disclosure from "#/components/Disclosure";
import { rowLink } from "#/components/row-link";
import { formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import { AssignmentTerms } from "./AssignmentTerms";
import type { HeldRole, HeldRoles } from "./held-roles";

type RolesProps = {
	/** Says what gives each role: a position, or the person's own assignment. */
	withSource?: boolean;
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
}: AssignedRolesProps) {
	return (
		<>
			{held.length > 0 ? (
				<Roles roles={held} withSource={withSource} />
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
}: RolesProps & { roles: readonly HeldRole[] }) {
	return (
		<ul className="list-none divide-y divide-border rounded-xl border border-border bg-surf">
			{roles.map(({ assignment, position }) => (
				<li
					key={assignment.id}
					className="relative px-4 py-3 text-sm text-text-col"
				>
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
				</li>
			))}
		</ul>
	);
}
