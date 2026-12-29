import type { Permission } from "#/features/roles/permission-labels";
import type { Role, RoleAssignment } from "#/features/roles/queries";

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

const starts = "2026-12-01T13:00:00Z";

/** The role `name` given to someone for the whole organization, as `GET /role-assignments` answers it. `principal` says who, or which position. */
export const roleAssignment = (
	name: string,
	{
		principal,
		...rest
	}: Partial<Omit<RoleAssignment, "principal">> & {
		principal?: Partial<RoleAssignment["principal"]>;
	} = {},
): RoleAssignment => {
	const who: RoleAssignment["principal"] = {
		type: "user",
		id: "marie",
		name: "Marie Joseph",
		code: null,
		unit: null,
		isInactive: false,
		...principal,
	};
	return {
		id: `${name} ${who.id}`,
		role: { id: name.toLowerCase().replaceAll(" ", "-"), name },
		principal: who,
		unit: null,
		includeSubUnits: false,
		validFrom: starts,
		validTo: null,
		state: "current",
		ineffectivePermissions: [],
		...rest,
	};
};
