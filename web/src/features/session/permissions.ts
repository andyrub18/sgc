import { ApiError } from "#/api/errors";
import type { CurrentUser } from "./queries";

/**
 * The permissions the SPA asks about, as `/bff/user` lists them (D5). The API checks them again: the SPA only hides what the user can't do.
 * A user holds them through the roles assigned to them in SGC (ADR-0007): Tenant Admin holds them all.
 * Those that every user holds aren't here (`organization.read`, `identity.users.lookup`): there's nothing to ask.
 */
export const permissions = {
	auditRead: "audit.read",
	auditVerify: "audit.verify",
	brandingManage: "tenancy.branding.manage",
	usersRead: "identity.users.read",
	usersManage: "identity.users.manage",
	rolesRead: "access.roles.read",
	rolesManage: "access.roles.manage",
	roleAssignmentsManage: "access.assignments.manage",
	organizationImport: "organization.import",
	// On some org units only, perhaps: `GET /units` says on which.
	structureManage: "organization.structure.manage",
	assignmentsManage: "organization.assignments.manage",
} as const;

export type Permission = (typeof permissions)[keyof typeof permissions];

export function can(user: CurrentUser, permission: Permission): boolean {
	return user.permissions.includes(permission);
}

/**
 * The `beforeLoad` of a page that needs `permission`. Without it, the page's loader doesn't run, and its `errorComponent`, `PageError`,
 * says that access is denied: the same error as the API's, whose own check comes after.
 */
export function requirePermission(permission: Permission) {
	return ({ context }: { context: { user: CurrentUser } }) => {
		if (!can(context.user, permission)) {
			throw new ApiError(403, "authorization.permission_missing");
		}
	};
}
