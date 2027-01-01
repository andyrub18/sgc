import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { formatDateTime } from "#/lib/format";
import { entry, factData } from "#/test/audit-facts";
import fr from "../../../messages/fr.json";
import AuditDetails from "./AuditDetails";
import { labelledActions } from "./actions";

afterEach(cleanup);

/** What the entry of an action says: each field as its label and its value, then each sentence. */
function details(
	action: string,
	data: Record<string, unknown> = factData[action],
): (string | [string, string])[] {
	cleanup();
	const { container } = render(
		<AuditDetails entry={entry(1, { action, data })} />,
	);
	return [...container.querySelectorAll("dt, p")].map((part) =>
		part.tagName === "P"
			? (part.textContent ?? "")
			: [part.textContent ?? "", part.nextElementSibling?.textContent ?? ""],
	);
}

const at = (iso: string) => formatDateTime(iso, "fr", "short");
const start = at("2026-12-01T13:00:00Z");
const end = at("2027-02-14T15:30:00Z");
const branch = "Agence de Pétion-Ville (PV)";
const cashier = "Caissier (CAI-PV)";
const director = "Directrice d'agence (DIR-PV)";

const wholeAssignment = [
	[fr.users_position, director],
	[fr.roles_where, fr.roles_inUnitAndBelow.replace("{unit}", branch)],
	[fr.organization_starts, start],
];

const said: Record<string, unknown[]> = {
	"identity.user.signed_in": [fr.audit_firstSignIn],
	"identity.user.signed_out": [],
	"identity.user.invited": [
		[fr.users_language, fr.users_languageHt],
		fr.audit_existingAccount,
	],
	"identity.user.invitation_resent": [],
	"identity.user.deactivated": [
		[fr.audit_status, `${fr.users_invited} → ${fr.organization_deactivated}`],
	],
	"identity.user.reactivated": [
		[fr.audit_status, `${fr.organization_deactivated} → ${fr.users_active}`],
	],
	"tenancy.branding.changed": [
		[fr.settings_displayName, "Unibank → Unibank SA"],
		[fr.settings_accentColor, "#1d4ed8 → #0f766e"],
	],
	"organization.unit.created": [
		[fr.audit_parent, "Direction générale (DG)"],
		[fr.organization_code, "DRH"],
		[fr.organization_type, "Direction"],
	],
	// Only what changed: the type stays the same.
	"organization.unit.changed": [
		[fr.organization_name, "Ressources humaines → Capital humain"],
		[fr.organization_code, "DRH → RH"],
	],
	"organization.unit.moved": [
		[fr.audit_parent, `Direction générale (DG) → ${branch}`],
	],
	"organization.unit.archived": [[fr.organization_code, "PAIE"]],
	"organization.unit.head_changed": [
		[fr.organization_head, `${director} → ${cashier}`],
	],
	"organization.position.created": [
		[fr.organization_unit, branch],
		[fr.organization_code, "CAI-PV"],
		[fr.organization_reportsTo, director],
	],
	"organization.position.changed": [
		[fr.organization_code, "CAI-PV → CAI-CAP"],
		[fr.organization_unit, `${branch} → Agence du Cap-Haïtien (CAP)`],
		[fr.organization_reportsTo, `${director} → ${fr.organization_none}`],
	],
	"organization.position.archived": [
		[fr.organization_unit, branch],
		[fr.organization_code, "CAI-PV"],
	],
	"organization.assignment.started": [
		[fr.users_position, cashier],
		[fr.organization_unit, branch],
		[fr.organization_kind, fr.organization_acting],
		[fr.organization_starts, start],
		[fr.organization_ends, end],
	],
	"organization.assignment.ended": [
		[fr.users_position, cashier],
		[fr.organization_unit, branch],
		[fr.organization_kind, fr.organization_primary],
		[fr.organization_starts, start],
		[fr.organization_ends, `${fr.audit_noEnd} → ${end}`],
		fr.audit_replaced,
	],
	"organization.chart.imported": [
		[
			fr.import_units,
			fr.audit_fileCounts
				.replace("{created}", "12")
				.replace("{updated}", "3")
				// French groups the digits with a narrow no-break space.
				.replace("{unchanged}", "1\u202f040"),
		],
		[
			fr.import_people,
			fr.audit_peopleCounts
				.replace("{created}", "6")
				.replace("{unchanged}", "2"),
		],
		[fr.import_units, "a".repeat(64)],
		[fr.import_people, "b".repeat(64)],
	],
	"access.role.created": [
		[fr.roles_description, "—"],
		[
			fr.roles_permissions,
			[
				fr.permission_organization_structure_manage,
				fr.permission_organization_assignments_manage,
				fr.permission_organization_import,
				fr.permission_identity_users_read,
				fr.permission_identity_users_manage,
				fr.permission_access_roles_read,
				fr.permission_access_roles_manage,
				fr.permission_access_assignments_manage,
				fr.permission_audit_read,
				fr.permission_audit_verify,
				fr.permission_tenancy_branding_manage,
			].join(", "),
		],
		fr.audit_roleOfSgc,
	],
	"access.role.changed": [
		[fr.audit_permissionsAdded, fr.permission_audit_verify],
		[fr.audit_permissionsRemoved, fr.permission_access_roles_read],
		[fr.organization_name, "Auditeur → Contrôle interne"],
	],
	"access.role.deleted": [
		[fr.roles_description, "Pour essayer"],
		[fr.roles_permissions, fr.roles_noPermission],
	],
	"access.role_assignment.granted": [
		...wholeAssignment,
		[fr.organization_ends, end],
	],
	"access.role_assignment.changed": [
		...wholeAssignment,
		[fr.organization_ends, `${end} → ${fr.audit_noEnd}`],
	],
	"access.role_assignment.revoked": [
		[fr.organization_person, "Marie Joseph"],
		[fr.roles_where, fr.roles_everywhere],
		[fr.organization_starts, start],
		[fr.organization_ends, `${fr.audit_noEnd} → ${at("2026-12-10T14:30:00Z")}`],
	],
};

describe("an entry's details", () => {
	it.each(labelledActions)("say what %s recorded", (action) => {
		expect(details(action)).toEqual(said[action]);
	});

	it("say when there was none before, or is none after", () => {
		const data = factData["organization.unit.moved"];
		expect(
			details("organization.unit.moved", { ...data, before: null }),
		).toEqual([[fr.audit_parent, `${fr.organization_topLevel} → ${branch}`]]);
		expect(
			details("organization.unit.created", {
				...factData["organization.unit.created"],
				parent: null,
			})[0],
		).toEqual([fr.audit_parent, fr.organization_topLevel]);
		expect(
			details("organization.unit.head_changed", {
				...factData["organization.unit.head_changed"],
				after: null,
			}),
		).toEqual([
			[fr.organization_head, `${director} → ${fr.organization_none}`],
		]);
		expect(
			details("organization.assignment.started", {
				...factData["organization.assignment.started"],
				endsAt: null,
			}).at(-1),
		).toEqual([fr.organization_ends, fr.audit_noEnd]);
		expect(
			details("access.role.changed", {
				before: { name: "A", description: "", permissions: [] },
				after: { name: "A", description: "Lit", permissions: [] },
			}),
		).toEqual([[fr.roles_description, "— → Lit"]]);
	});

	it("say that an assignment withdrawn before its start never took effect", () => {
		const never = "2027-01-15T13:00:00+00:00";
		const ended = (action: string, starts: string, ends: string) =>
			details(action, {
				...factData[action],
				[starts]: never,
				before: { [ends]: null },
				after: { [ends]: never },
				replacedBy: null,
			}).at(-1);

		expect(ended("organization.assignment.ended", "startsAt", "endsAt")).toBe(
			fr.audit_neverTookEffect,
		);
		expect(
			ended("access.role_assignment.revoked", "validFrom", "validTo"),
		).toBe(fr.audit_neverTookEffect);
	});

	it("say that a role counts on a unit alone", () => {
		expect(
			details("access.role_assignment.granted", {
				...factData["access.role_assignment.granted"],
				includeSubUnits: false,
			})[1],
		).toEqual([fr.roles_where, fr.roles_inUnit.replace("{unit}", branch)]);
	});

	it("say nothing more of a sign-in that isn't the first, nor of a new account", () => {
		expect(details("identity.user.signed_in", { firstSignIn: false })).toEqual(
			[],
		);
		expect(document.body.textContent).toBe("");
		expect(
			details("identity.user.invited", {
				language: "fr",
				existingAccount: false,
			}),
		).toEqual([[fr.users_language, fr.users_languageFr]]);
	});

	it("keep the files' hashes folded, under the counts", () => {
		details("organization.chart.imported");
		const hashes = screen.getByText(fr.audit_fileHashes).closest("details");
		expect(hashes?.open).toBe(false);
		expect(hashes?.textContent).toContain("a".repeat(64));
	});

	it("say which value came first to a screen reader too", () => {
		details("organization.unit.archived");
		expect(screen.queryByRole("img")).toBeNull();
		details("organization.unit.moved");
		screen.getByRole("img", { name: fr.audit_becomes });
	});

	it("show a value that this page doesn't know as it is", () => {
		expect(
			details("identity.user.deactivated", { previousStatus: "suspended" }),
		).toEqual([
			[fr.audit_status, `suspended → ${fr.organization_deactivated}`],
		]);
		expect(details("identity.user.invited", { language: "es" })).toEqual([
			[fr.users_language, "es"],
		]);
		expect(
			details("access.role.deleted", {
				name: "A",
				description: "",
				permissions: ["documents.read"],
			})[1],
		).toEqual([fr.roles_permissions, "documents.read"]);
	});

	// An entry changed outside SGC, or one from before a member was added: the page still shows the rest of the log.
	it.each(
		labelledActions,
	)("never break the page, whatever the data of %s", (action) => {
		expect(() => details(action, {})).not.toThrow();
		const members = [...Object.keys(factData[action]), "before", "after"];
		for (const value of [
			null,
			42,
			"x",
			[],
			{},
			{ unit: 1, permissions: "x" },
		]) {
			expect(() =>
				details(
					action,
					Object.fromEntries(members.map((member) => [member, value])),
				),
			).not.toThrow();
		}
	});

	it("show the data as it is for an action that this page doesn't know", () => {
		expect(
			details("documents.review.reminded", { days: 3, to: { team: "QA" } }),
		).toEqual([
			["days ", "3"],
			["to ", '{"team":"QA"}'],
		]);
	});
});
