import { useQueries } from "@tanstack/react-query";
import ErrorNotice from "#/components/ErrorNotice";
import Skeleton from "#/components/Skeleton";
import { AssignedRoles } from "#/features/roles/AssignedRoles";
import { AssignmentsSection } from "#/features/roles/AssignmentsSection";
import { heldRoles } from "#/features/roles/held-roles";
import { positionRolesQuery, userRolesQuery } from "#/features/roles/queries";
import { m } from "#/paraglide/messages";
import type { User } from "./queries";

/**
 * The roles a user has: their own, and those of the positions they hold now, each with what gives it and where it counts. Without the second,
 * the page would say that a branch manager can do nothing (project owner, 2026-12-28). It loads for whoever may read them.
 */
export default function UserRoles({ user }: { user: User }) {
	const { id, positions } = user;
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
		<AssignmentsSection
			id="user-roles"
			title={m.nav_roles()}
			// The API refuses to give a role to someone deactivated.
			assign={
				user.status === "deactivated"
					? undefined
					: {
							kind: "assignTo",
							recipient: { type: "user", id, name: user.displayName },
						}
			}
		>
			{(onAction) =>
				failed.length > 0 ? (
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
					<AssignedRoles
						held={held}
						past={past}
						none={m.users_noRoles()}
						withSource
						onAction={onAction}
					/>
				)
			}
		</AssignmentsSection>
	);
}
