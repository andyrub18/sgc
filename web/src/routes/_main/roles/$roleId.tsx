import { createFileRoute } from "@tanstack/react-router";
import PageError from "#/components/PageError";
import { permissionsQuery, roleQuery } from "#/features/roles/queries";
import { RoleDetails } from "#/features/roles/RoleDetails";
import { permissions, requirePermission } from "#/features/session/permissions";

export const Route = createFileRoute("/_main/roles/$roleId")({
	beforeLoad: requirePermission(permissions.rolesRead),
	loader: ({ context: { queryClient }, params: { roleId } }) =>
		Promise.all([
			queryClient.ensureQueryData(roleQuery(roleId)),
			queryClient.ensureQueryData(permissionsQuery),
		]),
	component: RolePage,
	errorComponent: PageError,
});

function RolePage() {
	const { roleId } = Route.useParams();
	return <RoleDetails key={roleId} roleId={roleId} />;
}
