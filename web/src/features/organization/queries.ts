import {
	type QueryKey,
	queryOptions,
	useMutation,
	useQueryClient,
} from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import type { components } from "#/api/schema";

/** The org chart: its active units, and whether the user may add one at the top level, or move one there. */
export type OrgUnitTree = components["schemas"]["OrgUnitTree"];
export type OrgUnit = components["schemas"]["OrgUnitTreeItem"];
export type OrgUnitDetails = components["schemas"]["OrgUnitWithPositions"];
/** What the user writes about a unit. */
export type OrgUnitFields = components["schemas"]["ChangeUnitRequest"];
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

/**
 * A change to the org chart. It's over once the page has `stale` again, so that a dialog closes on the chart as it is now.
 * A refusal loads it again too, without waiting: someone else may have changed it first.
 */
function useOrgChartChange<TVariables, TData>(
	change: (variables: TVariables) => Promise<TData>,
	stale: readonly QueryKey[],
) {
	const queryClient = useQueryClient();
	const reload = () =>
		Promise.all(
			stale.map((queryKey) => queryClient.invalidateQueries({ queryKey })),
		);
	return useMutation({
		mutationFn: change,
		onSuccess: reload,
		onError: () => void reload(),
	});
}

/** Creates a unit under `parentId`, or at the top level with `null` (`POST /api/v1/organization/units`). */
export const useCreateUnit = (parentId: string | null) =>
	useOrgChartChange(
		(fields: OrgUnitFields) =>
			unwrap(
				api.POST("/api/v1/organization/units", {
					body: { ...fields, parentId },
				}),
			),
		[organizationKeys.units()],
	);

/** Changes a unit's code, name and type (`PUT /api/v1/organization/units/{id}`). The position picker shows its name. */
export const useChangeUnit = (id: string) =>
	useOrgChartChange(
		(fields: OrgUnitFields) =>
			unwrap(
				api.PUT("/api/v1/organization/units/{id}", {
					params: { path: { id } },
					body: fields,
				}),
			),
		[
			organizationKeys.units(),
			organizationKeys.unit(id),
			organizationKeys.positions(),
		],
	);

/** Moves a unit and its sub-units under `parentId`, or to the top level with `null` (`POST /api/v1/organization/units/{id}/move`). */
export const useMoveUnit = (id: string) =>
	useOrgChartChange(
		(parentId: string | null) =>
			unwrap(
				api.POST("/api/v1/organization/units/{id}/move", {
					params: { path: { id } },
					body: { parentId },
				}),
			),
		[organizationKeys.units(), organizationKeys.unit(id)],
	);

/** Archives a unit that has no active sub-unit or position left (`POST /api/v1/organization/units/{id}/archive`). Nothing brings it back. */
export const useArchiveUnit = (id: string) =>
	useOrgChartChange(
		() =>
			unwrap(
				api.POST("/api/v1/organization/units/{id}/archive", {
					params: { path: { id } },
				}),
			),
		[organizationKeys.units(), organizationKeys.unit(id)],
	);
