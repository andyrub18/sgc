import { api, unwrap } from "#/api/client";
import { useChange } from "#/api/use-change";
import { roleKeys } from "#/features/roles/queries";
import { sessionKeys } from "#/features/session/queries";
import {
	type AssignmentFields,
	type OrgUnitFields,
	organizationKeys,
	type PositionFields,
} from "./queries";

// What the dialogs change. Apart from the queries, which pages without any of them load too, for their keys.

/** Creates a unit under `parentId`, or at the top level with `null` (`POST /api/v1/organization/units`). */
export const useCreateUnit = (parentId: string | null) =>
	useChange(
		(fields: OrgUnitFields) =>
			unwrap(
				api.POST("/api/v1/organization/units", {
					body: { ...fields, parentId },
				}),
			),
		[organizationKeys.units()],
	);

/** Changes a unit's code, name and type (`PUT /api/v1/organization/units/{id}`). Positions show their unit's name. */
export const useChangeUnit = (id: string) =>
	useChange(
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
	useChange(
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
	useChange(
		() =>
			unwrap(
				api.POST("/api/v1/organization/units/{id}/archive", {
					params: { path: { id } },
				}),
			),
		[organizationKeys.units(), organizationKeys.unit(id)],
	);

// A position shows in its unit, in the chart's counts, and in the positions at each end of its reporting lines: a change to one makes it all stale.

/** Creates a position (`POST /api/v1/organization/positions`). */
export const useCreatePosition = () =>
	useChange(
		(fields: PositionFields) =>
			unwrap(api.POST("/api/v1/organization/positions", { body: fields })),
		[organizationKeys.all],
	);

/** Changes a position's title, code, unit and reporting line (`PUT /api/v1/organization/positions/{id}`). */
export const useChangePosition = (id: string) =>
	useChange(
		(fields: PositionFields) =>
			unwrap(
				api.PUT("/api/v1/organization/positions/{id}", {
					params: { path: { id } },
					body: fields,
				}),
			),
		[organizationKeys.all],
	);

/** Archives a position that nobody holds, now or later, and that none reports to (`POST /api/v1/organization/positions/{id}/archive`). */
export const useArchivePosition = (id: string) =>
	useChange(
		() =>
			unwrap(
				api.POST("/api/v1/organization/positions/{id}/archive", {
					params: { path: { id } },
				}),
			),
		[organizationKeys.all, roleKeys.holders()],
	);

/** Makes one of the unit's positions its head, or leaves it without one with `null` (`PUT /api/v1/organization/units/{id}/head`). */
export const useSetHead = (unitId: string) =>
	useChange(
		(positionId: string | null) =>
			unwrap(
				api.PUT("/api/v1/organization/units/{id}/head", {
					params: { path: { id: unitId } },
					body: { positionId },
				}),
			),
		[organizationKeys.all],
	);

// An assignment gives its position's roles: the signed-in user's own permissions may change with it.

/** Gives the position to a user (`POST /api/v1/organization/positions/{id}/assignments`). */
export const startAssignment = (positionId: string, body: AssignmentFields) =>
	unwrap(
		api.POST("/api/v1/organization/positions/{id}/assignments", {
			params: { path: { id: positionId } },
			body,
		}),
	);

export const useStartAssignment = (positionId: string) =>
	useChange(
		(fields: AssignmentFields) => startAssignment(positionId, fields),
		[organizationKeys.all, sessionKeys.user()],
	);

/**
 * Ends an assignment at an instant, or now with `null` (`POST /api/v1/organization/assignments/{id}/end`).
 * One that hasn't started yet is withdrawn: the user never held the position.
 */
export const useEndAssignment = (id: string) =>
	useChange(
		(endsAt: string | null) =>
			unwrap(
				api.POST("/api/v1/organization/assignments/{id}/end", {
					params: { path: { id } },
					body: { endsAt },
				}),
			),
		[organizationKeys.all, sessionKeys.user()],
	);
