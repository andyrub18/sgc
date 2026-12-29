import { createFileRoute } from "@tanstack/react-router";
import PageError from "#/components/PageError";
import {
	permissionsQuery,
	roleHoldersQuery,
	roleQuery,
} from "#/features/roles/queries";
import { RoleDetails } from "#/features/roles/RoleDetails";
import { permissions, requirePermission } from "#/features/session/permissions";

export const Route = createFileRoute("/_main/roles/$roleId")({
	beforeLoad: requirePermission(permissions.rolesRead),
	loader: async ({ context: { queryClient }, params: { roleId } }) => {
		// The page doesn't wait for who has the role: it says itself how that goes.
		void queryClient.prefetchInfiniteQuery(roleHoldersQuery(roleId, false));
		void queryClient.prefetchInfiniteQuery(roleHoldersQuery(roleId, true));
		await Promise.all([
			queryClient.ensureQueryData(roleQuery(roleId)),
			queryClient.ensureQueryData(permissionsQuery),
		]);
	},
	component: RolePage,
	errorComponent: PageError,
});

function RolePage() {
	const { roleId } = Route.useParams();
	return <RoleDetails key={roleId} roleId={roleId} />;
}
