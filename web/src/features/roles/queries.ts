import { queryOptions } from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";

export const roleKeys = {
	all: ["roles"] as const,
	ofPosition: (positionId: string) =>
		[...roleKeys.all, "position", positionId] as const,
};

/**
 * The roles assigned to a position, which its holders get (`GET /api/v1/access/role-assignments`), the last 100, those that have ended included.
 * It takes `access.roles.read`.
 */
export const positionRolesQuery = (positionId: string) =>
	queryOptions({
		queryKey: roleKeys.ofPosition(positionId),
		queryFn: ({ signal }) =>
			unwrap(
				api.GET("/api/v1/access/role-assignments", {
					params: {
						query: {
							principalType: "position",
							principalId: positionId,
							pageSize: 100,
						},
					},
					signal,
				}),
			),
		staleTime: 10_000,
	});
