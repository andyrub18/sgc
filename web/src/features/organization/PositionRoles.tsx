import { useQuery } from "@tanstack/react-query";
import ErrorNotice from "#/components/ErrorNotice";
import Skeleton from "#/components/Skeleton";
import { AssignedRoles } from "#/features/roles/AssignedRoles";
import { heldRoles } from "#/features/roles/held-roles";
import { positionRolesQuery } from "#/features/roles/queries";
import { m } from "#/paraglide/messages";

/** The roles assigned to a position, which its holders get. It loads for whoever may read them: most users of the org chart may not. */
export default function PositionRoles({ positionId }: { positionId: string }) {
	const { data, error, refetch } = useQuery(positionRolesQuery(positionId));
	return (
		<section aria-labelledby="org-roles" className="grid gap-2">
			<h3 id="org-roles" className="text-sm font-bold text-text-col">
				{m.nav_roles()}
			</h3>
			{data ? (
				<AssignedRoles
					{...heldRoles(data.items, [])}
					none={m.organization_noRoles()}
				/>
			) : error ? (
				<ErrorNotice error={error} onRetry={() => void refetch()} />
			) : (
				<Skeleton className="h-16" />
			)}
		</section>
	);
}
