import type { components } from "#/api/schema";
import { m } from "#/paraglide/messages";

/** A permission of the catalog: its name, the module that owns it, and its reach (ADR-0028). */
export type Permission = components["schemas"]["PermissionResponse"];

type Label = {
	label: () => string;
	description: () => string;
	/** The permission without which SGC doesn't show where this one is used. */
	needs?: string;
};

/**
 * The permissions a role can give, by module, in the order they show: what lets a user read comes before what lets them change.
 * A message's key is `permission_` and the permission's name with its dots as underscores, with `_desc` for the description.
 * `PermissionMessagesTests` (.NET) fails for a permission of the catalog without its messages, and `messages.test.ts` for a message
 * that isn't here.
 */
const modules: Record<
	string,
	{ label: () => string; permissions: Record<string, Label> }
> = {
	organization: {
		label: m.permissionModule_organization,
		permissions: {
			"organization.structure.manage": {
				label: m.permission_organization_structure_manage,
				description: m.permission_organization_structure_manage_desc,
			},
			"organization.assignments.manage": {
				label: m.permission_organization_assignments_manage,
				description: m.permission_organization_assignments_manage_desc,
			},
			"organization.import": {
				label: m.permission_organization_import,
				description: m.permission_organization_import_desc,
			},
		},
	},
	identity: {
		label: m.permissionModule_identity,
		permissions: {
			"identity.users.read": {
				label: m.permission_identity_users_read,
				description: m.permission_identity_users_read_desc,
			},
			"identity.users.manage": {
				label: m.permission_identity_users_manage,
				description: m.permission_identity_users_manage_desc,
				needs: "identity.users.read",
			},
		},
	},
	access: {
		label: m.permissionModule_access,
		permissions: {
			"access.roles.read": {
				label: m.permission_access_roles_read,
				description: m.permission_access_roles_read_desc,
			},
			"access.roles.manage": {
				label: m.permission_access_roles_manage,
				description: m.permission_access_roles_manage_desc,
				needs: "access.roles.read",
			},
			"access.assignments.manage": {
				label: m.permission_access_assignments_manage,
				description: m.permission_access_assignments_manage_desc,
				needs: "access.roles.read",
			},
		},
	},
	audit: {
		label: m.permissionModule_audit,
		permissions: {
			"audit.read": {
				label: m.permission_audit_read,
				description: m.permission_audit_read_desc,
			},
			"audit.verify": {
				label: m.permission_audit_verify,
				description: m.permission_audit_verify_desc,
				needs: "audit.read",
			},
		},
	},
	tenancy: {
		label: m.permissionModule_tenancy,
		permissions: {
			"tenancy.branding.manage": {
				label: m.permission_tenancy_branding_manage,
				description: m.permission_tenancy_branding_manage_desc,
			},
		},
	},
};

/** The names of the permissions and of the modules that have a label here. */
export const labelledModules: readonly string[] = Object.keys(modules);
export const labelledPermissions: readonly string[] = Object.values(
	modules,
).flatMap(({ permissions }) => Object.keys(permissions));

export type PermissionGroup = {
	module: string;
	label: string;
	permissions: (Pick<Permission, "name" | "reach"> & {
		label: string;
		description: string | null;
		/** The name of the permission that this one is of no use without. */
		needs: string | null;
	})[];
};

/**
 * Permissions by module, with their labels, in the order of the table above. One that a newer server knows and this page doesn't yet comes last,
 * under its own name: leaving it out would say that the role doesn't give it.
 */
export function permissionGroups(
	permissions: readonly Permission[],
): PermissionGroup[] {
	const rank = (names: readonly string[], name: string) => {
		const index = names.indexOf(name);
		return index === -1 ? names.length : index;
	};
	const names = [...new Set(permissions.map(({ module }) => module))].sort(
		(a, b) => rank(labelledModules, a) - rank(labelledModules, b),
	);
	return names.map((name) => ({
		module: name,
		label: modules[name]?.label() ?? name,
		permissions: permissions
			.filter(({ module }) => module === name)
			.sort(
				(a, b) =>
					rank(labelledPermissions, a.name) - rank(labelledPermissions, b.name),
			)
			.map(({ name: permission, reach }) => {
				const label = modules[name]?.permissions[permission];
				return {
					name: permission,
					reach,
					label: label?.label() ?? permission,
					description: label?.description() ?? null,
					needs: label?.needs ?? null,
				};
			}),
	}));
}

/** The labels of permissions given by their names, in the order of the table above. A name that this page doesn't know yet comes last, as it is. */
export function permissionLabels(names: readonly string[]): string[] {
	const labels = new Map(
		Object.values(modules).flatMap(({ permissions }) =>
			Object.entries(permissions),
		),
	);
	return [
		...labelledPermissions.filter((name) => names.includes(name)),
		...names.filter((name) => !labels.has(name)),
	].map((name) => labels.get(name)?.label() ?? name);
}
