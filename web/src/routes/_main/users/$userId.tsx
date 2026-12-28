import { createFileRoute } from "@tanstack/react-router";
import PageError from "#/components/PageError";
import { userAssignmentsQuery } from "#/features/organization/queries";
import { userRolesQuery } from "#/features/roles/queries";
import {
	can,
	permissions,
	requirePermission,
} from "#/features/session/permissions";
import { userQuery } from "#/features/users/queries";
import { UserDetails } from "#/features/users/UserDetails";

export const Route = createFileRoute("/_main/users/$userId")({
	beforeLoad: requirePermission(permissions.usersRead),
	loader: async ({ context: { queryClient, user }, params: { userId } }) => {
		// The page doesn't wait for these two: each says itself how that goes.
		void queryClient.prefetchQuery(userAssignmentsQuery(userId));
		if (can(user, permissions.rolesRead)) {
			void queryClient.prefetchQuery(userRolesQuery(userId));
		}
		await queryClient.ensureQueryData(userQuery(userId));
	},
	component: UserPage,
	errorComponent: PageError,
});

function UserPage() {
	const { userId } = Route.useParams();
	return <UserDetails key={userId} userId={userId} />;
}
