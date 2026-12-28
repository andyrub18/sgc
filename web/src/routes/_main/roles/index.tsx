import { createFileRoute } from "@tanstack/react-router";
import PageError from "#/components/PageError";
import { rolesQuery } from "#/features/roles/queries";
import { RoleList } from "#/features/roles/RoleList";
import { permissions, requirePermission } from "#/features/session/permissions";

export const Route = createFileRoute("/_main/roles/")({
	beforeLoad: requirePermission(permissions.rolesRead),
	loader: ({ context: { queryClient } }) => {
		// The page doesn't wait for the list: it says itself how that goes.
		void queryClient.prefetchQuery(rolesQuery);
	},
	component: RoleList,
	errorComponent: PageError,
});
