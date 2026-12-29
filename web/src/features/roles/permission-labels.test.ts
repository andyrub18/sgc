import { afterEach, describe, expect, it } from "vitest";
import { getLocale, overwriteGetLocale } from "#/paraglide/runtime";
import { catalog } from "#/test/roles";
import en from "../../../messages/en.json";
import fr from "../../../messages/fr.json";
import ht from "../../../messages/ht.json";
import {
	labelledModules,
	labelledPermissions,
	type Permission,
	permissionGroups,
	permissionLabels,
} from "./permission-labels";

const files: Record<string, Record<string, string>> = { fr, ht, en };
const given = catalog.filter(({ reach }) => reach !== "everyUser");
const names = (groups: ReturnType<typeof permissionGroups>) =>
	groups.map(({ module, permissions }) => [
		module,
		permissions.map(({ name }) => name),
	]);

const language = getLocale;
afterEach(() => overwriteGetLocale(language));

describe("the permissions' labels", () => {
	it("are those of the messages, which a .NET test compares with the catalog", () => {
		const keys = Object.keys(fr).filter((key) => /^permission_/.test(key));
		expect(keys).toEqual(
			labelledPermissions.flatMap((name) => {
				const key = `permission_${name.replaceAll(".", "_")}`;
				return [key, `${key}_desc`];
			}),
		);
		expect(
			Object.keys(fr).filter((key) => /^permissionModule_/.test(key)),
		).toEqual(labelledModules.map((name) => `permissionModule_${name}`));
	});

	it.each([
		"fr",
		"ht",
		"en",
	] as const)("are each permission's own, in %s", (locale) => {
		overwriteGetLocale(() => locale);
		const groups = permissionGroups(given);

		expect(groups.flatMap(({ permissions }) => permissions)).toHaveLength(
			given.length,
		);
		for (const { module, label, permissions } of groups) {
			expect(label).toBe(files[locale][`permissionModule_${module}`]);
			for (const permission of permissions) {
				const key = `permission_${permission.name.replaceAll(".", "_")}`;
				expect(permission.label).toBe(files[locale][key]);
				expect(permission.description).toBe(files[locale][`${key}_desc`]);
			}
		}
	});
});

describe("a permission of no use without another", () => {
	it("names it: the one that shows where it's used", () => {
		const needs = permissionGroups(given)
			.flatMap(({ permissions }) => permissions)
			.flatMap(({ name, needs }) => (needs === null ? [] : [[name, needs]]));

		// The guards of the pages (`requirePermission`) and the parts of a page that show to some users only (`can`) decide it.
		expect(needs).toEqual([
			["identity.users.manage", "identity.users.read"],
			["access.roles.manage", "access.roles.read"],
			["access.assignments.manage", "access.roles.read"],
			["audit.verify", "audit.read"],
		]);
	});
});

describe("permissions by module", () => {
	it("come in the same order, whatever the API's, what reads before what changes", () => {
		const expected = [
			[
				"organization",
				[
					"organization.structure.manage",
					"organization.assignments.manage",
					"organization.import",
				],
			],
			["identity", ["identity.users.read", "identity.users.manage"]],
			[
				"access",
				[
					"access.roles.read",
					"access.roles.manage",
					"access.assignments.manage",
				],
			],
			["audit", ["audit.read", "audit.verify"]],
			["tenancy", ["tenancy.branding.manage"]],
		];
		expect(names(permissionGroups(given))).toEqual(expected);
		expect(names(permissionGroups([...given].reverse()))).toEqual(expected);
	});

	it("leave out the modules that have none", () => {
		expect(
			names(permissionGroups(given.filter(({ module }) => module === "audit"))),
		).toEqual([["audit", ["audit.read", "audit.verify"]]]);
		expect(permissionGroups([])).toEqual([]);
	});

	it("keep one that this page doesn't know, last and under its own name", () => {
		const unknown: Permission[] = [
			{ name: "documents.read", module: "documents", reach: "orgUnit" },
			{ name: "audit.export", module: "audit", reach: "tenant" },
		];
		const groups = permissionGroups([
			...unknown,
			...given.filter(({ module }) => module === "audit"),
		]);

		expect(names(groups)).toEqual([
			["audit", ["audit.read", "audit.verify", "audit.export"]],
			["documents", ["documents.read"]],
		]);
		expect(groups[1].label).toBe("documents");
		expect(groups[1].permissions[0]).toEqual({
			name: "documents.read",
			reach: "orgUnit",
			label: "documents.read",
			description: null,
			needs: null,
		});
		expect(groups[0].permissions[2].label).toBe("audit.export");
	});
});

describe("permissions by name", () => {
	it("are their labels, in the order of the groups, and an unknown one last under its own name", () => {
		expect(
			permissionLabels([
				"documents.read",
				"audit.read",
				"access.roles.read",
				"identity.users.read",
			]),
		).toEqual([
			fr.permission_identity_users_read,
			fr.permission_access_roles_read,
			fr.permission_audit_read,
			"documents.read",
		]);
		expect(permissionLabels([])).toEqual([]);
	});
});
