import { queryOptions } from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import type { components } from "#/api/schema";

/** The org chart: its active units, and whether the user may add one at the top level, or move one there. */
export type OrgUnitTree = components["schemas"]["OrgUnitTree"];
export type OrgUnit = components["schemas"]["OrgUnitTreeItem"];
export type OrgUnitDetails = components["schemas"]["OrgUnitWithPositions"];
/** What the user writes about a unit. */
export type OrgUnitFields = components["schemas"]["ChangeUnitRequest"];
export type UnitPosition = components["schemas"]["UnitPosition"];
/** A position with its holders, current, future and past, and its reporting lines. */
export type OrgPosition = components["schemas"]["PositionWithHolders"];
/** What the user writes about a position. */
export type PositionFields = components["schemas"]["ChangePositionRequest"];
export type PositionHolder = components["schemas"]["PositionHolder"];
export type UserAssignment = components["schemas"]["UserAssignment"];
/** What the user writes about a new assignment. */
export type AssignmentFields = components["schemas"]["StartAssignmentRequest"];

export const organizationKeys = {
	all: ["organization"] as const,
	units: () => [...organizationKeys.all, "units"] as const,
	unit: (id: string) => [...organizationKeys.all, "unit", id] as const,
	positions: () => [...organizationKeys.all, "positions"] as const,
	position: (id: string) =>
		[...organizationKeys.positions(), "details", id] as const,
	positionSearch: (text: string) =>
		[...organizationKeys.positions(), "search", text] as const,
	assignments: (userId: string) =>
		[...organizationKeys.all, "assignments", userId] as const,
};

/** The org chart's active units (`GET /api/v1/organization/units`), sorted by name. The API gives them all at once: a tree is drawn whole. */
export const unitsQuery = queryOptions({
	queryKey: organizationKeys.units(),
	queryFn: ({ signal }) =>
		unwrap(api.GET("/api/v1/organization/units", { signal })),
	staleTime: 10_000,
});

/** A unit, archived or not, with its active positions and those who hold them now (`GET /api/v1/organization/units/{id}`). */
export const unitQuery = (id: string) =>
	queryOptions({
		queryKey: organizationKeys.unit(id),
		queryFn: ({ signal }) =>
			unwrap(
				api.GET("/api/v1/organization/units/{id}", {
					params: { path: { id } },
					signal,
				}),
			),
		staleTime: 10_000,
	});

/** A position, archived or not (`GET /api/v1/organization/positions/{id}`). */
export const positionQuery = (id: string) =>
	queryOptions({
		queryKey: organizationKeys.position(id),
		queryFn: ({ signal }) =>
			unwrap(
				api.GET("/api/v1/organization/positions/{id}", {
					params: { path: { id } },
					signal,
				}),
			),
		staleTime: 10_000,
	});

/** The first active positions, by title, whose title or code holds `text` (`GET /api/v1/organization/positions`): all of them without a text. */
export const positionSearchQuery = (text: string) =>
	queryOptions({
		queryKey: organizationKeys.positionSearch(text),
		queryFn: ({ signal }) =>
			unwrap(
				api.GET("/api/v1/organization/positions", {
					params: {
						// The API refuses an empty search.
						query: { pageSize: 20, search: text || undefined },
					},
					signal,
				}),
			),
		staleTime: 10_000,
	});

/** A user's last 100 assignments, the latest start first (`GET /api/v1/organization/assignments`). Every user may ask. */
export const userAssignmentsQuery = (userId: string) =>
	queryOptions({
		queryKey: organizationKeys.assignments(userId),
		queryFn: ({ signal }) =>
			unwrap(
				api.GET("/api/v1/organization/assignments", {
					params: { query: { userId, pageSize: 100 } },
					signal,
				}),
			),
		staleTime: 10_000,
	});
