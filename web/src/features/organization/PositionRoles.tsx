import { useQuery } from "@tanstack/react-query";
import ErrorNotice from "#/components/ErrorNotice";
import Skeleton from "#/components/Skeleton";
import { AssignedRoles } from "#/features/roles/AssignedRoles";
import { AssignmentsSection } from "#/features/roles/AssignmentsSection";
import { heldRoles } from "#/features/roles/held-roles";
import { positionRolesQuery } from "#/features/roles/queries";
import { m } from "#/paraglide/messages";
import type { OrgPosition } from "./queries";

/** The roles assigned to a position, which its holders get. It loads for whoever may read them: most users of the org chart may not. */
export default function PositionRoles({
	position: { id, title, unit },
}: {
	position: OrgPosition;
}) {
	const { data, error, refetch } = useQuery(positionRolesQuery(id));
	return (
		<AssignmentsSection
			id="org-roles"
			title={m.nav_roles()}
			assign={{
				kind: "assignTo",
				recipient: { type: "position", id, name: title, unit },
			}}
		>
			{(onAction) =>
				data ? (
					<AssignedRoles
						{...heldRoles(data.items, [])}
						none={m.organization_noRoles()}
						onAction={onAction}
					/>
				) : error ? (
					<ErrorNotice error={error} onRetry={() => void refetch()} />
				) : (
					<Skeleton className="h-16" />
				)
			}
		</AssignmentsSection>
	);
}
