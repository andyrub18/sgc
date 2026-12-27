import { queryOptions } from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import type { components } from "#/api/schema";

export type OrgUnit = components["schemas"]["OrgUnitTreeItem"];
export type OrgUnitDetails = components["schemas"]["OrgUnitWithPositions"];
export type UnitPosition = components["schemas"]["UnitPosition"];

export const organizationKeys = {
	all: ["organization"] as const,
	units: () => [...organizationKeys.all, "units"] as const,
	unit: (id: string) => [...organizationKeys.all, "unit", id] as const,
	positions: () => [...organizationKeys.all, "positions"] as const,
	positionSearch: (text: string) =>
		[...organizationKeys.positions(), "search", text] as const,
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
