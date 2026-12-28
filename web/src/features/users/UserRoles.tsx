import { useQueries } from "@tanstack/react-query";
import { Link } from "@tanstack/react-router";
import Badge from "#/components/Badge";
import Disclosure from "#/components/Disclosure";
import ErrorNotice from "#/components/ErrorNotice";
import { rowLink } from "#/components/row-link";
import Skeleton from "#/components/Skeleton";
import { assignmentDates } from "#/features/organization/assignments";
import {
	type HeldRole,
	heldRoles,
	roleScope,
} from "#/features/roles/held-roles";
import { positionRolesQuery, userRolesQuery } from "#/features/roles/queries";
import { formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import type { User } from "./queries";

/**
 * The roles a user has: their own, and those of the positions they hold now, each with what gives it and where it counts. Without the second,
 * the page would say that a branch manager can do nothing (project owner, 2026-12-28).
 */
export function UserRoles({ user: { id, positions } }: { user: User }) {
	const [own, ...ofPositions] = useQueries({
		queries: [
			userRolesQuery(id),
			...positions.map(({ position }) => positionRolesQuery(position.id)),
		],
	});
	const queries = [own, ...ofPositions];
	const failed = queries.filter((query) => query.isError);
	const loading = queries.some((query) => query.isPending);
	const { held, past } = heldRoles(
		own.data?.items ?? [],
		positions.map(({ position }, index) => ({
			position,
			assignments: ofPositions[index]?.data?.items ?? [],
		})),
	);

	return (
		<section aria-labelledby="user-roles" className="grid gap-2">
			<h3 id="user-roles" className="text-sm font-bold text-text-col">
				{m.nav_roles()}
			</h3>
			{failed.length > 0 ? (
				// Not the others alone: a list with a role missing would look complete.
				<ErrorNotice
					error={failed[0].error}
					onRetry={() => {
						for (const query of failed) void query.refetch();
					}}
				/>
			) : loading ? (
				<Skeleton className="h-16" />
			) : (
				<>
					{held.length > 0 ? (
						<Roles roles={held} />
					) : (
						<p className="text-sm text-muted">{m.users_noRoles()}</p>
					)}
					{past.length > 0 && (
						<Disclosure
							summary={m.users_pastRoles({
								count: formatNumber(past.length, getLocale()),
							})}
						>
							<Roles roles={past} />
						</Disclosure>
					)}
				</>
			)}
		</section>
	);
}

function Roles({ roles }: { roles: readonly HeldRole[] }) {
	return (
		<ul className="list-none divide-y divide-border rounded-xl border border-border bg-surf">
			{roles.map(({ assignment, position }) => {
				const { id, role, state, validFrom, validTo } = assignment;
				const upcoming = state === "future";
				return (
					<li key={id} className="relative px-4 py-3 text-sm text-text-col">
						<div className="flex flex-wrap items-center gap-x-2 gap-y-1">
							<Link
								to="/roles/$roleId"
								params={{ roleId: role.id }}
								className={rowLink}
							>
								{role.name}
							</Link>
							{upcoming && <Badge>{m.organization_upcoming()}</Badge>}
						</div>
						<p className="wrap-anywhere">{roleScope(assignment)}</p>
						<p className="mt-0.5 wrap-anywhere text-xs text-muted">
							{position === null
								? m.roles_toPerson()
								: m.roles_toPosition({ position: position.title })}
						</p>
						<p className="text-xs text-muted">
							{assignmentDates(
								{ startsAt: validFrom, endsAt: validTo },
								upcoming,
							)}
						</p>
					</li>
				);
			})}
		</ul>
	);
}
