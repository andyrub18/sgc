import { useQueryClient } from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import type { components } from "#/api/schema";
import { useChange } from "#/api/use-change";
import { organizationKeys } from "#/features/organization/queries";
import { sessionKeys } from "#/features/session/queries";
import { type Role, roleKeys, rolesQuery } from "./queries";

// What an administrator does to roles. Apart from the queries, which pages without any of this load too, for their keys.

type RoleFields = components["schemas"]["CreateRoleRequest"];
type RoleAssignmentFields =
	components["schemas"]["CreateRoleAssignmentRequest"];

/** What a change to what a role gives makes stale, and to whom. The user may be among them: what they may do then changes too, on each unit. */
const rights = [roleKeys.all, sessionKeys.user(), organizationKeys.all];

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
		rights,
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

/** Gives a role to a user or a position (`POST /api/v1/access/role-assignments`). */
export const useAssignRole = () =>
	useChange(
		(fields: RoleAssignmentFields) =>
			unwrap(api.POST("/api/v1/access/role-assignments", { body: fields })),
		rights,
	);

/** Gives a role assignment another end, or none with `null` (`PUT /api/v1/access/role-assignments/{id}/end`). */
export const useChangeAssignmentEnd = (id: string) =>
	useChange(
		(validTo: string | null) =>
			unwrap(
				api.PUT("/api/v1/access/role-assignments/{id}/end", {
					params: { path: { id } },
					body: { validTo },
				}),
			),
		rights,
	);

/** Ends a role assignment now (`POST /api/v1/access/role-assignments/{id}/revoke`). One that hasn't started yet never gives the role. */
export const useRevokeAssignment = (id: string) =>
	useChange(
		() =>
			unwrap(
				api.POST("/api/v1/access/role-assignments/{id}/revoke", {
					params: { path: { id } },
				}),
			),
		rights,
	);
