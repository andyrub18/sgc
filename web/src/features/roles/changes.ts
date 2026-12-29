import { useQueryClient } from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import type { components } from "#/api/schema";
import { useChange } from "#/api/use-change";
import { organizationKeys } from "#/features/organization/queries";
import { sessionKeys } from "#/features/session/queries";
import { type Role, roleKeys, rolesQuery } from "./queries";

// What an administrator does to roles. Apart from the queries, which pages without any of this load too, for their keys.

type RoleFields = components["schemas"]["CreateRoleRequest"];

/** Creates a role (`POST /api/v1/access/roles`). */
export const useCreateRole = () =>
	useChange(
		(fields: RoleFields) =>
			unwrap(api.POST("/api/v1/access/roles", { body: fields })),
		[roleKeys.all],
	);

/**
 * Changes a role's name, description and permissions (`PUT /api/v1/access/roles/{id}`). `role` is the one the user started from: its version
 * goes with the change, and the API refuses it when the role has changed since (`access.role.concurrent_change`).
 *
 * The user may hold the role: what they may do is loaded again, and the org chart with it, which says it for each unit.
 */
export const useChangeRole = ({ id, version }: Pick<Role, "id" | "version">) =>
	useChange(
		(fields: RoleFields) =>
			unwrap(
				api.PUT("/api/v1/access/roles/{id}", {
					params: { path: { id } },
					body: { ...fields, version },
				}),
			),
		[roleKeys.all, sessionKeys.user(), organizationKeys.all],
	);

/**
 * Deletes a role that was never assigned (`DELETE /api/v1/access/roles/{id}`). Only the list is loaded again: the role's own page would ask
 * for a role that's gone.
 */
export function useDeleteRole(id: string) {
	const queryClient = useQueryClient();
	return useChange(async () => {
		await unwrap(
			api.DELETE("/api/v1/access/roles/{id}", { params: { path: { id } } }),
		);
		// The list shows what it had until it's loaded again: not the role that the user has just deleted.
		queryClient.setQueryData(rolesQuery.queryKey, (roles) =>
			roles?.filter((role) => role.id !== id),
		);
	}, [roleKeys.list()]);
}
