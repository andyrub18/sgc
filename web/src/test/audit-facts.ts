import type { components } from "#/api/schema";

type AuditEntry = components["schemas"]["AuditEntryResponse"];

const administrator = "0193b0c4-5f1e-7a00-8000-000000000001";

/** An entry of the audit log, by an administrator at 2026-12-10 14:30 UTC and `seq` seconds. */
export function entry(seq: number, fields: Partial<AuditEntry>): AuditEntry {
	const at = new Date(Date.UTC(2026, 11, 10, 14, 30, seq)).toISOString();
	return {
		seq,
		id: `0193b0c4-5f1e-7a00-8000-${String(seq).padStart(12, "0")}`,
		occurredAt: at,
		recordedAt: at,
		action: "identity.user.signed_out",
		actorUserId: administrator,
		actorDisplay: "Marie Joseph",
		onBehalfOfUserId: null,
		subjectType: "user",
		subjectId: administrator,
		subjectDisplay: "Marie Joseph",
		data: {},
		ip: "192.0.2.10",
		userAgent: null,
		correlationId: null,
		...fields,
	};
}

const id = (last: string) =>
	`019b1c2e-0000-7000-8000-${last.padStart(12, "0")}`;

const branch = { id: id("b1"), code: "PV", name: "Agence de Pétion-Ville" };
const otherBranch = {
	id: id("b2"),
	code: "CAP",
	name: "Agence du Cap-Haïtien",
};
const headOffice = { id: id("b3"), code: "DG", name: "Direction générale" };
const director = { id: id("a1"), code: "DIR-PV", title: "Directrice d'agence" };
const cashier = { id: id("a2"), code: "CAI-PV", title: "Caissier" };
const branchRole = { id: id("c1"), name: "Responsable d'agence" };
const marie = { id: id("e1"), name: "Marie Joseph" };
const start = "2026-12-01T13:00:00+00:00";
const end = "2027-02-14T15:30:00+00:00";

const roleAssignment = {
	role: branchRole,
	principal: {
		type: "position",
		id: director.id,
		name: director.title,
		code: director.code,
	},
	unit: branch,
	includeSubUnits: true,
	validFrom: start,
};
const assignment = {
	position: cashier,
	unit: branch,
	user: marie,
	kind: "primary",
	startsAt: start,
};

/**
 * What each action records, as the log's API gives it: the members and the values of the facts' tests (.NET, `Contracts/*FactsTests` and
 * `UserEventsTests`, one per module).
 */
export const factData: Record<string, Record<string, unknown>> = {
	"identity.user.signed_in": { firstSignIn: true },
	"identity.user.signed_out": {},
	"tenancy.branding.changed": {
		before: { displayName: "Unibank", accentColor: "#1d4ed8" },
		after: { displayName: "Unibank SA", accentColor: "#0f766e" },
	},
	"organization.unit.created": {
		parent: headOffice,
		code: "DRH",
		name: "Ressources humaines",
		type: "Direction",
	},
	"organization.unit.changed": {
		before: { code: "DRH", name: "Ressources humaines", type: "Direction" },
		after: { code: "RH", name: "Capital humain", type: "Direction" },
	},
	"organization.unit.moved": { before: headOffice, after: branch },
	"organization.unit.archived": { code: "PAIE", name: "Paie" },
	"organization.unit.head_changed": { before: director, after: cashier },
	"organization.position.created": {
		unit: branch,
		code: "CAI-PV",
		title: "Caissier",
		reportsTo: director,
	},
	"organization.position.changed": {
		before: {
			unit: branch,
			code: "CAI-PV",
			title: "Caissier",
			reportsTo: director,
		},
		after: {
			unit: otherBranch,
			code: "CAI-CAP",
			title: "Caissier",
			reportsTo: null,
		},
	},
	"organization.position.archived": {
		unit: branch,
		code: "CAI-PV",
		title: "Caissier",
	},
	"organization.assignment.started": {
		...assignment,
		kind: "acting",
		endsAt: end,
	},
	"organization.assignment.ended": {
		...assignment,
		before: { endsAt: null },
		after: { endsAt: end },
		replacedBy: id("d2"),
	},
	"organization.chart.imported": {
		units: { sha256: "a".repeat(64), created: 12, updated: 3, unchanged: 1040 },
		positions: null,
		people: { sha256: "b".repeat(64), created: 6, updated: 0, unchanged: 2 },
	},
	"access.role.created": {
		name: "Administrateur",
		description: "",
		permissions: [
			"access.assignments.manage",
			"access.roles.manage",
			"access.roles.read",
			"audit.read",
			"audit.verify",
			"identity.users.manage",
			"identity.users.read",
			"organization.assignments.manage",
			"organization.import",
			"organization.structure.manage",
			"tenancy.branding.manage",
		],
		templateKey: "tenant_admin",
	},
	"access.role.changed": {
		before: {
			name: "Auditeur",
			description: "Lit",
			permissions: ["access.roles.read", "audit.read"],
		},
		after: {
			name: "Contrôle interne",
			description: "Lit",
			permissions: ["audit.read", "audit.verify"],
		},
	},
	"access.role.deleted": {
		name: "Essai",
		description: "Pour essayer",
		permissions: [],
		templateKey: null,
	},
	"access.role_assignment.granted": { ...roleAssignment, validTo: end },
	"access.role_assignment.changed": {
		...roleAssignment,
		before: { validTo: end },
		after: { validTo: null },
	},
	"access.role_assignment.revoked": {
		...roleAssignment,
		principal: { type: "user", id: marie.id, name: marie.name, code: null },
		unit: null,
		includeSubUnits: false,
		before: { validTo: null },
		after: { validTo: "2026-12-10T14:30:00+00:00" },
	},
	"identity.user.invited": { language: "ht", existingAccount: true },
	"identity.user.invitation_resent": {},
	"identity.user.deactivated": { previousStatus: "invited" },
	"identity.user.reactivated": { status: "active" },
};

const subjects: Record<string, string | null> = {
	"tenancy.branding.changed": "Unibank SA",
	"organization.unit.created": "Ressources humaines",
	"organization.unit.changed": "Capital humain",
	"organization.unit.moved": "Paie",
	"organization.unit.archived": "Paie",
	"organization.unit.head_changed": "Agence de Pétion-Ville",
	"organization.position.created": "Caissier",
	"organization.position.changed": "Caissier",
	"organization.position.archived": "Caissier",
	"organization.assignment.started": "Marie Joseph · Caissier",
	"organization.assignment.ended": "Marie Joseph · Caissier",
	"organization.chart.imported": null,
	"access.role.created": "Administrateur",
	"access.role.changed": "Contrôle interne",
	"access.role.deleted": "Essai",
	"access.role_assignment.granted":
		"Responsable d'agence · Directrice d'agence",
	"access.role_assignment.changed":
		"Responsable d'agence · Directrice d'agence",
	"access.role_assignment.revoked": "Responsable d'agence · Marie Joseph",
};

/** An entry for each action that the audit log records. */
export const everyFact: readonly AuditEntry[] = Object.entries(factData).map(
	([action, data], index) =>
		entry(index + 1, {
			action,
			data,
			subjectDisplay: action in subjects ? subjects[action] : "Jean Pierre",
		}),
);
