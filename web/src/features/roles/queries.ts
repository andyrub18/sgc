import { queryOptions } from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import type { components } from "#/api/schema";

/** A role given to a user or to a position, for the whole organization or on a unit. */
export type RoleAssignment = components["schemas"]["RoleAssignmentResponse"];
type PrincipalType = components["schemas"]["PrincipalType"];

export const roleKeys = {
	all: ["roles"] as const,
	of: (type: PrincipalType, id: string) => [...roleKeys.all, type, id] as const,
};

/**
 * The roles assigned to a user or a position (`GET /api/v1/access/role-assignments`), the last 100, those that have ended included.
 * It takes `access.roles.read`.
 */
const rolesOf = (principalType: PrincipalType, principalId: string) =>
	queryOptions({
		queryKey: roleKeys.of(principalType, principalId),
		queryFn: ({ signal }) =>
			unwrap(
				api.GET("/api/v1/access/role-assignments", {
					params: { query: { principalType, principalId, pageSize: 100 } },
					signal,
				}),
			),
		staleTime: 10_000,
	});

/** The roles assigned to a position, which its holders get. */
export const positionRolesQuery = (positionId: string) =>
	rolesOf("position", positionId);

/** The roles assigned to a user themselves. They also get those of the positions they hold. */
export const userRolesQuery = (userId: string) => rolesOf("user", userId);
