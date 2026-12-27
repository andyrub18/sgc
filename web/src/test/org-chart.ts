import type { OrgUnit } from "#/features/organization/queries";
import type { Permission } from "#/features/session/permissions";
import type { CurrentUser } from "#/features/session/queries";

/** The signed-in user, as `/bff/user` answers. */
export const signedIn = (permissions: Permission[] = []): CurrentUser => ({
	id: "0193b0c4-5f1e-7a00-8000-000000000001",
	displayName: "Marie Joseph",
	email: null,
	locale: null,
	theme: null,
	tourCompleted: true,
	tenant: { displayName: "Unibank", accentColor: "#1d4ed8" },
	permissions,
});

/** An active org unit as `GET /units` lists it, which the user may not change. */
export const unit = (
	id: string,
	parentId: string | null,
	name: string,
	rest: Partial<OrgUnit> = {},
): OrgUnit => ({
	id,
	parentId,
	code: id.toUpperCase(),
	name,
	type: "Direction",
	status: "active",
	depth: 0,
	head: null,
	positionCount: 0,
	vacantPositionCount: 0,
	canManageStructure: false,
	canManageAssignments: false,
	...rest,
});
