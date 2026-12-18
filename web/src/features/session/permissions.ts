import type { CurrentUser } from "./queries";

/**
 * The permissions the SPA asks about, as `/bff/user` lists them (D5). The API checks them again: the SPA only hides what the user can't do.
 * A user holds them through the roles assigned to them in SGC (ADR-0007): Tenant Admin holds them all.
 */
export const permissions = {
	auditRead: "audit.read",
	auditVerify: "audit.verify",
	brandingManage: "tenancy.branding.manage",
} as const;

export type Permission = (typeof permissions)[keyof typeof permissions];

export function can(user: CurrentUser, permission: Permission): boolean {
	return user.permissions.includes(permission);
}
