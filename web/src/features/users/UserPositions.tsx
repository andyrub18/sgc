import { useQuery } from "@tanstack/react-query";
import { Link } from "@tanstack/react-router";
import Badge from "#/components/Badge";
import Disclosure from "#/components/Disclosure";
import ErrorNotice from "#/components/ErrorNotice";
import { rowLink } from "#/components/row-link";
import Skeleton from "#/components/Skeleton";
import { assignmentDates } from "#/features/organization/assignment-dates";
import {
	type UserAssignment,
	userAssignmentsQuery,
} from "#/features/organization/queries";
import { formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";

/** The positions a user holds, will hold, and held, each with a link to the org chart. */
export function UserPositions({ userId }: { userId: string }) {
	const { data, error, refetch } = useQuery(userAssignmentsQuery(userId));
	const inState = (state: UserAssignment["state"]) =>
		data?.items.filter((assignment) => assignment.state === state) ?? [];
	const past = inState("past");
	// The soonest first.
	const held = [...inState("current"), ...inState("future").reverse()];

	return (
		<section aria-labelledby="user-positions" className="grid gap-2">
			<h3 id="user-positions" className="text-sm font-bold text-text-col">
				{m.organization_positions()}
			</h3>
			{data ? (
				<>
					{held.length > 0 ? (
						<Assignments assignments={held} />
					) : (
						<p className="text-sm text-muted">{m.users_noPosition()}</p>
					)}
					{past.length > 0 && (
						<Disclosure
							summary={m.users_pastPositions({
								count: formatNumber(past.length, getLocale()),
							})}
						>
							<Assignments assignments={past} />
						</Disclosure>
					)}
				</>
			) : error ? (
				<ErrorNotice error={error} onRetry={() => void refetch()} />
			) : (
				<Skeleton className="h-16" />
			)}
		</section>
	);
}

function Assignments({
	assignments,
}: {
	assignments: readonly UserAssignment[];
}) {
	return (
		<ul className="list-none divide-y divide-border rounded-xl border border-border bg-surf">
			{assignments.map((assignment) => {
				const { id, position, unit, kind, state } = assignment;
				return (
					<li key={id} className="relative px-4 py-3">
						<div className="flex flex-wrap items-center gap-x-2 gap-y-1">
							{/* The link covers the row: a target large enough for a finger. */}
							<Link
								to="/organization"
								search={{ unit: unit.id, position: position.id }}
								className={rowLink}
							>
								{position.title}
							</Link>
							{kind === "acting" && <Badge>{m.organization_acting()}</Badge>}
							{state === "future" && <Badge>{m.organization_upcoming()}</Badge>}
						</div>
						<p className="wrap-anywhere text-sm text-text-col">{unit.name}</p>
						<p className="mt-0.5 text-xs text-muted">
							{assignmentDates(assignment, state === "future")}
						</p>
					</li>
				);
			})}
		</ul>
	);
}
