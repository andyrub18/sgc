import { describe, expect, it } from "vitest";
import fr from "../../../messages/fr.json";
import { heldRoles, roleScope } from "./held-roles";
import type { RoleAssignment } from "./queries";

const assignment = (
	name: string,
	state: RoleAssignment["state"] = "current",
	rest: Partial<RoleAssignment> = {},
): RoleAssignment => ({
	id: `${name} ${state}`,
	role: { id: name, name },
	principal: {
		type: "user",
		id: "u",
		name: "Marie Joseph",
		code: null,
		unit: null,
		isInactive: false,
	},
	unit: null,
	includeSubUnits: false,
	validFrom: "2026-12-01T13:00:00Z",
	validTo: null,
	state,
	ineffectivePermissions: [],
	...rest,
});

const director = { id: "p-dir", title: "Directrice d'agence" };
const names = (roles: ReturnType<typeof heldRoles>["held"]) =>
	roles.map(({ assignment: { role }, position }) => [
		role.name,
		position?.title ?? null,
	]);

describe("a user's roles", () => {
	it("are their own and those of their positions, by name, then those that start later", () => {
		const { held } = heldRoles(
			[assignment("Zélé", "future"), assignment("Lecteur")],
			[
				{
					position: director,
					assignments: [
						assignment("Équipe", "current"),
						assignment("Auditeur", "future"),
						assignment("Responsable"),
					],
				},
			],
		);

		expect(names(held)).toEqual([
			["Équipe", director.title],
			["Lecteur", null],
			["Responsable", director.title],
			["Auditeur", director.title],
			["Zélé", null],
		]);
	});

	it("that are over are their own only, the last ended first", () => {
		const { held, past } = heldRoles(
			[
				assignment("Ancien", "past", { validTo: "2026-12-02T13:00:00Z" }),
				assignment("Récent", "past", { validTo: "2026-12-20T13:00:00Z" }),
			],
			// The position gave it before this user held it, perhaps.
			[{ position: director, assignments: [assignment("Autre", "past")] }],
		);

		expect(held).toEqual([]);
		expect(names(past)).toEqual([
			["Récent", null],
			["Ancien", null],
		]);
	});
});

describe("where a role counts", () => {
	const unit = { id: "pv", code: "PV", name: "Pétion-Ville" };

	it("is the organization, a unit alone, or a unit and below", () => {
		expect(roleScope({ unit: null, includeSubUnits: false })).toBe(
			fr.roles_everywhere,
		);
		expect(roleScope({ unit, includeSubUnits: false })).toBe(
			fr.roles_inUnit.replace("{unit}", unit.name),
		);
		expect(roleScope({ unit, includeSubUnits: true })).toBe(
			fr.roles_inUnitAndBelow.replace("{unit}", unit.name),
		);
	});
});
