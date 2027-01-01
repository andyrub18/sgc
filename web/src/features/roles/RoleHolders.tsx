import { useInfiniteQuery } from "@tanstack/react-query";
import { Link } from "@tanstack/react-router";
import { Briefcase } from "lucide-react";
import { useRef } from "react";
import Avatar from "#/components/Avatar";
import Badge from "#/components/Badge";
import Disclosure from "#/components/Disclosure";
import { MoreRows } from "#/components/MoreRows";
import { rowLink } from "#/components/row-link";
import Skeleton from "#/components/Skeleton";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { initials } from "#/lib/initials";
import { m } from "#/paraglide/messages";
import {
	AssignmentButtons,
	AssignmentsSection,
	type OnAssignmentAction,
} from "./AssignmentsSection";
import { AssignmentTerms } from "./AssignmentTerms";
import { type Role, type RoleAssignment, roleHoldersQuery } from "./queries";

/**
 * The users and the positions that have a role or will, and on demand those that had it. A position shows as itself, with a link to its holders:
 * the role is the position's, whoever holds it (project owner, 2026-12-29).
 */
export function RoleHolders({ role }: { role: Role }) {
	const now = useInfiniteQuery(roleHoldersQuery(role.id, false));
	const past = useInfiniteQuery(roleHoldersQuery(role.id, true));
	const held = now.data?.pages.flatMap(({ items }) => items) ?? [];
	const ended = past.data?.pages.flatMap(({ items }) => items) ?? [];
	return (
		<AssignmentsSection
			id="role-holders"
			title={m.roles_holders()}
			assign={{ kind: "assignRole", role }}
		>
			{(onAction) => (
				<>
					{now.isPending ? (
						<Skeleton className="h-16" />
					) : (
						<>
							{now.data && held.length === 0 && (
								<p className="text-sm text-muted">{m.roles_noHolder()}</p>
							)}
							{held.some(({ principal }) => principal.type === "position") && (
								<p className="max-w-prose text-sm text-muted">
									{m.roles_holdersNote()}
								</p>
							)}
							<Holders assignments={held} query={now} onAction={onAction} />
						</>
					)}
					{ended.length > 0 ? (
						<Disclosure summary={m.roles_pastHolders()}>
							<div className="grid gap-3">
								<Holders assignments={ended} query={past} />
							</div>
						</Disclosure>
					) : (
						// Why they don't show, if so: without a word, the page would say that there are none. Once, when neither list loads.
						!now.isError && <Holders assignments={ended} query={past} />
					)}
				</>
			)}
		</AssignmentsSection>
	);
}

type HoldersProps = {
	assignments: readonly RoleAssignment[];
	query: Parameters<typeof MoreRows>[0]["query"];
	/** Changes one's end, or revokes it, for whoever may. */
	onAction?: OnAssignmentAction;
};

function Holders({ assignments, query, onAction }: HoldersProps) {
	const list = useRef<HTMLUListElement>(null);
	return (
		<>
			{assignments.length > 0 && (
				<ul
					ref={list}
					className="list-none divide-y divide-border rounded-xl border border-border bg-surf"
				>
					{assignments.map((assignment) => (
						<Holder
							key={assignment.id}
							assignment={assignment}
							onAction={onAction}
						/>
					))}
				</ul>
			)}
			<MoreRows list={list} count={assignments.length} query={query} />
		</>
	);
}

function Holder({
	assignment,
	onAction,
}: { assignment: RoleAssignment } & Pick<HoldersProps, "onAction">) {
	const { id, name, type, code, unit, isInactive } = assignment.principal;
	// Every user reads the org chart, but a user's page takes a permission.
	const linked =
		can(useSignedInUser(), permissions.usersRead) || type === "position";
	return (
		<li
			// "Show more" goes on at a row without a link too.
			tabIndex={linked ? undefined : -1}
			className="relative flex items-start gap-3 px-4 py-3 text-sm text-text-col outline-none"
		>
			{/* The initials repeat the name, and the line under a position's name says what it is. */}
			<span aria-hidden="true">
				{type === "user" ? (
					<Avatar av={initials(name)} sz={32} />
				) : (
					<span className="flex size-8 items-center justify-center rounded-full bg-accent-light text-accent-text">
						<Briefcase size={16} />
					</span>
				)}
			</span>
			<div className="flex min-w-0 flex-1 flex-wrap items-center gap-x-4 gap-y-2">
				<div className="min-w-0 flex-1 basis-52">
					<div className="flex flex-wrap items-center gap-x-2 gap-y-1">
						{type === "position" ? (
							<Link
								to="/organization"
								search={{ unit: unit?.id, position: id }}
								className={rowLink}
							>
								{name}
							</Link>
						) : linked ? (
							<Link
								to="/users/$userId"
								params={{ userId: id }}
								className={rowLink}
							>
								{name}
							</Link>
						) : (
							<span className="min-w-0 wrap-anywhere font-semibold">
								{name}
							</span>
						)}
						{assignment.state === "future" && (
							<Badge>{m.organization_upcoming()}</Badge>
						)}
						{isInactive && (
							<Badge tone="red">
								{type === "user"
									? m.organization_deactivated()
									: m.organization_positionArchived()}
							</Badge>
						)}
					</div>
					{type === "position" && (
						<p className="wrap-anywhere text-xs text-muted">
							{m.roles_position({ code: code ?? "", unit: unit?.name ?? "" })}
						</p>
					)}
					<AssignmentTerms assignment={assignment} />
				</div>
				{onAction && (
					<AssignmentButtons
						assignment={assignment}
						name={name}
						onAction={onAction}
					/>
				)}
			</div>
		</li>
	);
}
