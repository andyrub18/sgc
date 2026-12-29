import type { Permission } from "#/features/roles/permission-labels";
import type { Role } from "#/features/roles/queries";

/** The permission catalog, as `GET /permissions` answers: every permission, by name, those that every user holds included. */
export const catalog: Permission[] = (
	[
		["access.assignments.manage", "tenant"],
		["access.roles.manage", "tenant"],
		["access.roles.read", "tenant"],
		["audit.read", "tenant"],
		["audit.verify", "tenant"],
		["identity.me.manage", "everyUser"],
		["identity.users.lookup", "everyUser"],
		["identity.users.manage", "tenant"],
		["identity.users.read", "tenant"],
		["organization.assignments.manage", "orgUnit"],
		["organization.import", "tenant"],
		["organization.read", "everyUser"],
		["organization.structure.manage", "orgUnit"],
		["tenancy.branding.manage", "tenant"],
		["tenancy.branding.read", "everyUser"],
	] as const
).map(([name, reach]) => ({ name, module: name.split(".")[0], reach }));

/** A role as `GET /roles/{id}` answers it, whose id is its name in lowercase. */
export const role = (
	name: string,
	permissions: string[] = [],
	rest: Partial<Role> = {},
): Role => ({
	id: name.toLowerCase().replaceAll(" ", "-"),
	name,
	description: "",
	permissions,
	templateKey: null,
	isBuiltIn: false,
	version: "1",
	...rest,
});

/** The administrator role: it gives whatever a role can. */
export const administrator = role(
	"Administrateur",
	catalog.filter(({ reach }) => reach !== "everyUser").map(({ name }) => name),
	{
		description: "Gère toute l'organisation.",
		templateKey: "tenant-admin",
		isBuiltIn: true,
	},
);
