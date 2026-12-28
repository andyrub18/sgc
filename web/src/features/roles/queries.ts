import { queryOptions } from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import type { components } from "#/api/schema";

/** A role, with the names of the permissions it gives. */
export type Role = components["schemas"]["RoleResponse"];
/** A role given to a user or to a position, for the whole organization or on a unit. */
export type RoleAssignment = components["schemas"]["RoleAssignmentResponse"];
type PrincipalType = components["schemas"]["PrincipalType"];

export const roleKeys = {
	all: ["roles"] as const,
	list: () => [...roleKeys.all, "list"] as const,
	details: (id: string) => [...roleKeys.all, "details", id] as const,
	catalog: () => [...roleKeys.all, "catalog"] as const,
	of: (type: PrincipalType, id: string) => [...roleKeys.all, type, id] as const,
};

/**
 * Every role, by name (`GET /api/v1/access/roles`): an organization has a few dozen at most, so its pages are read one after the other.
 * It takes `access.roles.read`, as all of these do.
 */
export const rolesQuery = queryOptions({
	queryKey: roleKeys.list(),
	queryFn: async ({ signal }) => {
		const roles: Role[] = [];
		let cursor: string | undefined;
		do {
			const page = await unwrap(
				api.GET("/api/v1/access/roles", {
					params: { query: { pageSize: 100, cursor } },
					signal,
				}),
			);
			roles.push(...page.items);
			cursor = page.nextCursor ?? undefined;
		} while (cursor !== undefined);
		return roles;
	},
	staleTime: 10_000,
});

/** A role (`GET /api/v1/access/roles/{id}`). */
export const roleQuery = (id: string) =>
	queryOptions({
		queryKey: roleKeys.details(id),
		queryFn: ({ signal }) =>
			unwrap(
				api.GET("/api/v1/access/roles/{id}", {
					params: { path: { id } },
					signal,
				}),
			),
		staleTime: 10_000,
	});

/** The permission catalog (`GET /api/v1/access/permissions`): every permission SGC has, with its module and its reach. Only a new version changes it. */
export const permissionsQuery = queryOptions({
	queryKey: roleKeys.catalog(),
	queryFn: ({ signal }) =>
		unwrap(api.GET("/api/v1/access/permissions", { signal })),
	staleTime: 10_000,
});

/**
 * The roles assigned to a user or a position (`GET /api/v1/access/role-assignments`), the last 100, those that have ended included.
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
