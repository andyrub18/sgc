import { createFileRoute } from "@tanstack/react-router";
import PageError from "#/components/PageError";
import { permissionsQuery, rolesQuery } from "#/features/roles/queries";
import { RoleList } from "#/features/roles/RoleList";
import { permissions, requirePermission } from "#/features/session/permissions";

export const Route = createFileRoute("/_main/roles/")({
	beforeLoad: requirePermission(permissions.rolesRead),
	loader: ({ context: { queryClient } }) => {
		// The page doesn't wait for the list: it says itself how that goes.
		void queryClient.prefetchQuery(rolesQuery);
		// For the form that creates a role, and for each role's page.
		void queryClient.prefetchQuery(permissionsQuery);
	},
	component: RoleList,
	errorComponent: PageError,
});
