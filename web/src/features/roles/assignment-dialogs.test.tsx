import {
	cleanup,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { OrgPosition } from "#/features/organization/queries";
import type { Permission } from "#/features/session/permissions";
import type { User } from "#/features/users/queries";
import { formatDateTime } from "#/lib/format";
import { renderApp } from "#/test/app";
import {
	choose,
	description,
	dialogClosed,
	field,
	itFollowsTheKeyboard,
	openDialog,
	picker,
	submit,
	type,
} from "#/test/dialog";
import { json, problem, stubFetch } from "#/test/fetch";
import { signedIn, unit } from "#/test/org-chart";
import { administrator, catalog, role, roleAssignment } from "#/test/roles";
import fr from "../../../messages/fr.json";
import type { Role, RoleAssignment } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const auditor = role("Auditeur", ["audit.read", "audit.verify"]);
const manager = role("Responsable d'agence", [
	"organization.assignments.manage",
	"audit.read",
]);
const pv = { id: "pv", code: "PV", name: "Agence de Pétion-Ville" };
const cap = { id: "cap", code: "CAP", name: "Agence du Cap-Haïtien" };
const director: OrgPosition = {
	id: "pv-dir",
	code: "DIR-PV",
	title: "Directrice d'agence",
	unit: pv,
	isHead: true,
	reportsTo: null,
	status: "active",
	current: [],
	future: [],
	past: [],
	reports: [],
};
const marie: User = {
	id: "marie",
	displayName: "Marie Joseph",
	email: "marie@example.org",
	status: "active",
	lastSignedInAt: "2026-12-28T14:05:00Z",
	invitation: null,
	positions: [
		{
			assignmentId: "a1",
			position: {
				id: director.id,
				code: director.code,
				title: director.title,
			},
			unit: pv,
			kind: "primary",
		},
	],
};
const directorPrincipal = {
	type: "position",
	id: director.id,
	name: director.title,
	code: director.code,
	unit: pv,
} as const;

const start = "2026-12-01T13:00:00Z";
const later = "2027-01-31T22:00:00Z";
const at = (iso: string) => formatDateTime(iso, "fr", "short");

type Body = Record<string, unknown>;
type Served = {
	assignments?: RoleAssignment[];
	user?: User;
	permissions?: Permission[];
	/** What the signed-in user may do once something has changed. */
	permissionsAfter?: Permission[];
	/** The answer to a change, instead of making it. */
	refuse?: () => Response | undefined;
	/** Whether the permission catalog can't be loaded. */
	catalogDown?: () => boolean;
};

const administers: Permission[] = [
	"access.roles.read",
	"access.assignments.manage",
	"identity.users.read",
];

/** The API with the role assignments in memory: a change shows in the next answers. */
function serve({
	assignments: initial = [],
	user = marie,
	permissions = administers,
	permissionsAfter = permissions,
	refuse = () => undefined,
	catalogDown = () => false,
}: Served = {}) {
	let assignments = initial;
	const changes: [what: string, body: Body | null][] = [];
	const roles: Role[] = [administrator, auditor, manager];
	const list = (items: unknown[]) => json(200, { items, nextCursor: null });

	const give = (body: Body): RoleAssignment => {
		const given = roles.find(({ id }) => id === body.roleId) as Role;
		return roleAssignment(given.name, {
			id: `new-${changes.length}`,
			principal:
				body.principalType === "position"
					? directorPrincipal
					: { id: String(body.principalId), name: "Paul Louis" },
			unit: [pv, cap].find(({ id }) => id === body.unitId) ?? null,
			includeSubUnits: body.includeSubUnits === true,
			validTo: (body.validTo as string | null) ?? null,
		});
	};
	const change = async (path: string, request: Request) => {
		const text = await request.text();
		const body = text === "" ? null : (JSON.parse(text) as Body);
		changes.push([`${request.method} ${path}`, body]);
		const refusal = refuse();
		if (refusal) return refusal;
		const [, id, what] = path.split("/");
		if (id === undefined && body) assignments = [give(body), ...assignments];
		else {
			assignments = assignments.map((each) =>
				each.id !== decodeURIComponent(id)
					? each
					: what === "revoke"
						? { ...each, state: "past", validTo: start }
						: { ...each, validTo: body?.validTo as string | null },
			);
		}
		return json(200, {});
	};

	stubFetch(({ method, path, request }) => {
		const { pathname, searchParams } = new URL(path, "http://sgc.test");
		const [area, kind, id] = pathname.replace("/api/v1/", "").split("/");
		if (method !== "GET") {
			return change(pathname.replace("/api/v1/access/", ""), request);
		}
		if (pathname === "/bff/user") {
			return json(
				200,
				signedIn(changes.length > 0 ? permissionsAfter : permissions),
			);
		}
		switch (`${area}/${kind}`) {
			case "access/permissions":
				return catalogDown()
					? problem(403, "http.forbidden")
					: json(200, { items: catalog });
			case "access/roles":
				return id === undefined
					? list(roles)
					: json(
							200,
							roles.find((each) => each.id === decodeURIComponent(id)),
						);
			case "access/role-assignments": {
				const ended = searchParams.get("ended");
				return list(
					assignments.filter(
						({ role, principal, state }) =>
							(searchParams.get("roleId") ?? role.id) === role.id &&
							(searchParams.get("principalId") ?? principal.id) ===
								principal.id &&
							(ended === null || (ended === "true") === (state === "past")),
					),
				);
			}
			case "users/marie":
				return json(200, user);
			case "users/lookup":
				return list([
					{ id: "paul", displayName: "Paul Louis", email: "paul@example.org" },
				]);
			case "organization/units":
				return id === undefined
					? json(200, {
							items: [unit("cap", null, cap.name), unit("pv", null, pv.name)],
							canManageTopLevel: false,
						})
					: json(200, { ...unit("pv", null, pv.name), positions: [] });
			case "organization/positions":
				return id === undefined ? list([director]) : json(200, director);
			default:
				return list([]);
		}
	});
	return changes;
}

const pages = {
	role: "/roles/auditeur",
	administrator: "/roles/administrateur",
	person: "/users/marie",
	position: "/organization?unit=pv&position=pv-dir",
};
/** Opens a page, and waits for its list of role assignments. */
async function open(page: keyof typeof pages) {
	renderApp(pages[page]);
	const section = await screen.findByRole("region", {
		name:
			page === "role" || page === "administrator"
				? fr.roles_holders
				: fr.nav_roles,
	});
	await waitFor(() =>
		expect(section.querySelector("li, p, [role=alert]")).not.toBeNull(),
	);
	return section;
}

const dialog = () => within(screen.getByRole("dialog"));
const radio = (name: string) =>
	dialog().getByRole<HTMLInputElement>("radio", {
		name: new RegExp(`^${name}`),
	});
const where = () =>
	within(dialog().getByRole("radiogroup", { name: fr.roles_where }));
const alert = () => screen.findByRole("alert");
const withName = (text: string, name: string) => text.replace("{name}", name);
const create = "POST role-assignments";

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("giving a role from its page", () => {
	it("to a position, on a unit and its sub-units, from a date to another", async () => {
		const changes = serve();
		const section = await open("role");
		const opener = await openDialog(fr.roles_assignThis);
		expect(
			screen.getByRole("dialog", { name: /«\sAuditeur\s»$/ }),
		).toBeTruthy();

		// The position first: it keeps the role when its holder changes.
		expect(radio(fr.roles_aPosition).checked).toBe(true);
		await choose(fr.users_position, "Directrice");
		fireEvent.click(radio(fr.roles_oneUnit));
		await choose(fr.organization_unit, "Agence de Pétion");
		const below = dialog().getByRole<HTMLInputElement>("checkbox");
		expect(below.checked).toBe(false);
		fireEvent.click(below);
		type(fr.organization_starts, "30/12/2099");
		type(fr.organization_ends, "31/12/2099");
		submit(fr.roles_assignSubmit);

		await dialogClosed();
		expect(changes).toEqual([
			[
				create,
				{
					roleId: "auditeur",
					principalType: "position",
					principalId: "pv-dir",
					unitId: "pv",
					includeSubUnits: true,
					validFrom: new Date(2099, 11, 30).toISOString(),
					validTo: new Date(2099, 11, 31).toISOString(),
				},
			],
		]);
		expect(within(section).getByRole("link").textContent).toBe(
			"Directrice d'agence",
		);
		expect(document.activeElement).toBe(opener);
	});

	it("to a person, on the whole organization", async () => {
		const changes = serve();
		await open("role");
		await openDialog(fr.roles_assignThis);

		await choose(fr.users_position, "Directrice");
		fireEvent.click(radio(fr.roles_aPerson));
		// Not the position chosen just before.
		expect(picker(fr.organization_person).value).toBe("");
		type(fr.organization_person, "paul");
		await choose(fr.organization_person, "Paul");
		fireEvent.click(radio(fr.roles_everywhere));
		submit(fr.roles_assignSubmit);

		await dialogClosed();
		expect(changes).toEqual([
			[
				create,
				{
					roleId: "auditeur",
					principalType: "user",
					principalId: "paul",
					unitId: null,
					includeSubUnits: false,
					validFrom: null,
					validTo: null,
				},
			],
		]);
	});

	it("sends nothing until the user has said to whom and where", async () => {
		const changes = serve();
		await open("role");
		await openDialog(fr.roles_assignThis);
		// Nobody gives a role on the whole organization by accident.
		expect(radio(fr.roles_everywhere).checked).toBe(false);
		expect(radio(fr.roles_oneUnit).checked).toBe(false);
		submit(fr.roles_assignSubmit);

		await waitFor(() =>
			expect(description(picker(fr.users_position))).toEqual([
				fr.err_validation_required,
			]),
		);
		const group = dialog().getByRole("radiogroup", { name: fr.roles_where });
		expect(group.getAttribute("aria-invalid")).toBe("true");
		expect(description(group)).toEqual([fr.err_validation_required]);
		await waitFor(() =>
			expect(document.activeElement).toBe(picker(fr.users_position)),
		);

		// The next one to correct is then the group: the focus goes to its first button.
		await choose(fr.users_position, "Directrice");
		submit(fr.roles_assignSubmit);
		await waitFor(() =>
			expect(document.activeElement).toBe(radio(fr.roles_everywhere)),
		);
		fireEvent.click(radio(fr.roles_oneUnit));
		expect(group.getAttribute("aria-invalid")).toBe("false");
		submit(fr.roles_assignSubmit);
		await waitFor(() =>
			expect(description(picker(fr.organization_unit))).toEqual([
				fr.err_validation_required,
			]),
		);
		expect(changes).toEqual([]);

		// The unit that was missing no longer matters.
		fireEvent.click(radio(fr.roles_everywhere));
		submit(fr.roles_assignSubmit);
		await dialogClosed();
		expect(changes[0][1]).toMatchObject({
			unitId: null,
			includeSubUnits: false,
		});
	});

	it("forgets the unit when the role is for the whole organization in the end", async () => {
		const changes = serve();
		await open("role");
		await openDialog(fr.roles_assignThis);
		await choose(fr.users_position, "Directrice");
		fireEvent.click(radio(fr.roles_oneUnit));
		await choose(fr.organization_unit, "Agence du Cap");
		fireEvent.click(dialog().getByRole("checkbox"));
		fireEvent.click(radio(fr.roles_everywhere));
		submit(fr.roles_assignSubmit);

		await dialogClosed();
		expect(changes[0][1]).toMatchObject({
			unitId: null,
			includeSubUnits: false,
		});
	});

	it("names what it gives nothing of on a unit, and lets it be given there", async () => {
		serve();
		await open("role");
		await openDialog(fr.roles_assignThis);
		const nothing = fr.roles_noEffect.replace(
			"{permissions}",
			`${fr.permission_audit_read}, ${fr.permission_audit_verify}`,
		);
		const note = () =>
			dialog()
				.getAllByRole("status")
				.map(({ textContent }) => textContent);
		expect(note()).not.toContain(nothing);

		fireEvent.click(radio(fr.roles_oneUnit));
		await waitFor(() => expect(note()).toContain(nothing));
		fireEvent.click(radio(fr.roles_everywhere));
		expect(note()).not.toContain(nothing);
	});

	it("gives the administrator role for the whole organization only, and says why", async () => {
		serve();
		await open("administrator");
		await openDialog(fr.roles_assignThis);

		expect(where().getAllByRole("radio")).toHaveLength(1);
		expect(radio(fr.roles_everywhere).checked).toBe(false);
		expect(
			description(dialog().getByRole("radiogroup", { name: fr.roles_where })),
		).toEqual([fr.roles_everywhereOnly]);
	});

	it.each([
		["user_deactivated", 409, () => picker(fr.users_position)],
		["position_archived", 409, () => picker(fr.users_position)],
		["position_not_found", 404, () => picker(fr.users_position)],
		["unit_archived", 409, () => picker(fr.organization_unit)],
		["unit_not_found", 404, () => picker(fr.organization_unit)],
		["end_in_past", 400, () => field(fr.organization_ends)],
		["end_not_after_start", 400, () => field(fr.organization_ends)],
	] as const)("says %s next to its field, and can be sent again as it is", async (code, status, at) => {
		let refused = true;
		const changes = serve({
			refuse: () =>
				refused ? problem(status, `access.role_assignment.${code}`) : undefined,
		});
		await open("role");
		await openDialog(fr.roles_assignThis);
		await choose(fr.users_position, "Directrice");
		fireEvent.click(radio(fr.roles_oneUnit));
		await choose(fr.organization_unit, "Agence de Pétion");
		submit(fr.roles_assignSubmit);

		const message = fr[`err_access_role_assignment_${code}`];
		await waitFor(() => expect(description(at())).toContain(message));
		expect(screen.queryByRole("alert")).toBeNull();

		refused = false;
		submit(fr.roles_assignSubmit);
		await dialogClosed();
		expect(changes).toHaveLength(2);
	});

	it.each([
		["access.role_assignment.already_assigned", 409],
		// The role isn't a field here: the page is about it.
		["access.role.not_found", 404],
	] as const)("says %s under the fields", async (code, status) => {
		let refused = true;
		serve({ refuse: () => (refused ? problem(status, code) : undefined) });
		await open("role");
		await openDialog(fr.roles_assignThis);
		await choose(fr.users_position, "Directrice");
		fireEvent.click(radio(fr.roles_everywhere));
		submit(fr.roles_assignSubmit);

		expect((await alert()).textContent).toBe(
			fr[`err_${code.replaceAll(".", "_")}` as keyof typeof fr],
		);
		refused = false;
		submit(fr.roles_assignSubmit);
		await dialogClosed();
	});

	it("no longer says why the time before, once it's sent again", async () => {
		let code = "already_assigned";
		serve({
			refuse: () => problem(409, `access.role_assignment.${code}`),
		});
		await open("role");
		await openDialog(fr.roles_assignThis);
		await choose(fr.users_position, "Directrice");
		fireEvent.click(radio(fr.roles_everywhere));
		submit(fr.roles_assignSubmit);
		await alert();

		code = "position_archived";
		submit(fr.roles_assignSubmit);
		await waitFor(() =>
			expect(description(picker(fr.users_position))).toEqual([
				fr.err_access_role_assignment_position_archived,
			]),
		);
		expect(screen.queryByRole("alert")).toBeNull();
	});

	it("refuses a date half typed", async () => {
		const changes = serve();
		await open("role");
		await openDialog(fr.roles_assignThis);
		await choose(fr.users_position, "Directrice");
		fireEvent.click(radio(fr.roles_everywhere));
		type(fr.organization_starts, "31/12");
		type(fr.organization_ends, "31/12");
		submit(fr.roles_assignSubmit);

		for (const label of [fr.organization_starts, fr.organization_ends]) {
			await waitFor(() =>
				expect(description(field(label))).toContain(fr.err_validation_format),
			);
		}
		expect(changes).toEqual([]);
	});
});

describe("giving a role from a person's page", () => {
	it("asks which one", async () => {
		const changes = serve();
		await open("person");
		await openDialog(fr.roles_assign);
		expect(screen.getByRole("dialog", { name: /Marie Joseph$/ })).toBeTruthy();
		submit(fr.roles_assignSubmit);
		await waitFor(() =>
			expect(description(picker(fr.roles_role))).toEqual([
				fr.err_validation_required,
			]),
		);

		fireEvent.click(picker(fr.roles_role));
		await waitFor(() => expect(screen.getAllByRole("option")).toHaveLength(3));
		fireEvent.change(picker(fr.roles_role), { target: { value: "agence" } });
		await waitFor(() => expect(screen.getAllByRole("option")).toHaveLength(1));
		await choose(fr.roles_role, "Responsable");
		fireEvent.click(radio(fr.roles_oneUnit));
		// Only what counts for the whole organization alone: managing a unit's assignments does count there.
		await waitFor(() =>
			expect(screen.getByRole("dialog").textContent).toContain(
				fr.roles_noEffect.replace("{permissions}", fr.permission_audit_read),
			),
		);
		// No unit is suggested for a person.
		expect(picker(fr.organization_unit).value).toBe("");
		await choose(fr.organization_unit, "Agence du Cap");
		submit(fr.roles_assignSubmit);

		await dialogClosed();
		expect(changes).toEqual([
			[
				create,
				{
					roleId: manager.id,
					principalType: "user",
					principalId: "marie",
					unitId: "cap",
					includeSubUnits: false,
					validFrom: null,
					validTo: null,
				},
			],
		]);
	});

	it("takes the unit back from the administrator role, chosen after it", async () => {
		const changes = serve();
		await open("person");
		await openDialog(fr.roles_assign);
		await choose(fr.roles_role, "Auditeur");
		fireEvent.click(radio(fr.roles_oneUnit));
		await choose(fr.organization_unit, "Agence du Cap");
		await choose(fr.roles_role, "Administrateur");

		expect(where().getAllByRole("radio")).toHaveLength(1);
		expect(radio(fr.roles_everywhere).checked).toBe(false);
		expect(
			screen.queryByRole("combobox", { name: fr.organization_unit }),
		).toBeNull();
		submit(fr.roles_assignSubmit);
		await waitFor(() =>
			expect(document.activeElement).toBe(radio(fr.roles_everywhere)),
		);
		expect(changes).toEqual([]);

		fireEvent.click(radio(fr.roles_everywhere));
		submit(fr.roles_assignSubmit);
		await dialogClosed();
		expect(changes[0][1]).toMatchObject({
			roleId: "administrateur",
			unitId: null,
			includeSubUnits: false,
		});
	});

	it("says next to the role that it's gone", async () => {
		serve({ refuse: () => problem(404, "access.role.not_found") });
		await open("person");
		await openDialog(fr.roles_assign);
		await choose(fr.roles_role, "Auditeur");
		fireEvent.click(radio(fr.roles_everywhere));
		submit(fr.roles_assignSubmit);

		await waitFor(() =>
			expect(description(picker(fr.roles_role))).toEqual([
				fr.err_access_role_not_found,
			]),
		);
	});

	it("says it when what a role gives on a unit can't be known", async () => {
		let down = true;
		serve({ catalogDown: () => down });
		await open("person");
		await openDialog(fr.roles_assign);
		await choose(fr.roles_role, "Auditeur");
		expect(screen.queryByRole("alert")).toBeNull();
		fireEvent.click(radio(fr.roles_oneUnit));
		await alert();

		down = false;
		fireEvent.click(dialog().getByRole("button", { name: fr.c_retry }));
		await waitFor(() =>
			expect(screen.getByRole("dialog").textContent).toContain(
				fr.permission_audit_verify,
			),
		);
	});
});

describe("giving a role from a position", () => {
	it("suggests its own unit and those under it, once the user says it's for one unit", async () => {
		const changes = serve();
		await open("position");
		await openDialog(fr.roles_assign);
		expect(
			screen.getByRole("dialog", { name: /Directrice d'agence$/ }),
		).toBeTruthy();
		expect(radio(fr.roles_oneUnit).checked).toBe(false);
		await choose(fr.roles_role, "Responsable");
		fireEvent.click(radio(fr.roles_oneUnit));
		expect(picker(fr.organization_unit).value).toBe(pv.name);
		expect(dialog().getByRole<HTMLInputElement>("checkbox").checked).toBe(true);
		submit(fr.roles_assignSubmit);

		await dialogClosed();
		expect(changes).toEqual([
			[
				create,
				{
					roleId: manager.id,
					principalType: "position",
					principalId: "pv-dir",
					unitId: "pv",
					includeSubUnits: true,
					validFrom: null,
					validTo: null,
				},
			],
		]);
		expect(
			await screen.findByRole("link", { name: manager.name }),
		).toBeTruthy();
	});
});

const own = roleAssignment("Auditeur", { id: "own", validTo: later });
const changeOf = (name: string) => withName(fr.roles_changeEndOf, name);
const revokeOf = (name: string) => withName(fr.roles_revokeOf, name);

describe("the end of a role assignment", () => {
	it("changes, from the one it has", async () => {
		const changes = serve({ assignments: [own] });
		const section = await open("role");
		const opener = await openDialog(changeOf("Marie Joseph"));
		// Which one it is: who has the role, where and when.
		const [summary] = description(screen.getByRole("dialog"));
		for (const text of [
			"Marie Joseph",
			"Auditeur",
			fr.roles_everywhere,
			at(later),
		]) {
			expect(summary).toContain(text);
		}
		expect(field(fr.organization_ends).value).toBe(
			formatDateTime(later, "fr", "short").slice(0, 10),
		);

		type(fr.organization_ends, "31/12/2099");
		submit(fr.c_save);
		await dialogClosed();
		const [[what, body]] = changes;
		expect(what).toBe("PUT role-assignments/own/end");
		expect(new Date(String(body?.validTo)).getFullYear()).toBe(2099);
		expect(section.textContent).toContain("31/12/2099");
		expect(document.activeElement).toBe(opener);
	});

	it("goes away", async () => {
		const changes = serve({ assignments: [own] });
		await open("person");
		await openDialog(changeOf("Auditeur"));
		type(fr.organization_ends, "");
		fireEvent.change(
			dialog().getByLabelText(
				fr.date_time.replace("{label}", fr.organization_ends),
			),
			{ target: { value: "" } },
		);
		submit(fr.c_save);

		await dialogClosed();
		expect(changes).toEqual([
			["PUT role-assignments/own/end", { validTo: null }],
		]);
	});

	it.each([
		["end_in_past", 400],
		["end_not_after_start", 400],
		["already_assigned", 409],
	] as const)("says %s next to the date", async (code, status) => {
		serve({
			assignments: [own],
			refuse: () => problem(status, `access.role_assignment.${code}`),
		});
		await open("role");
		await openDialog(changeOf("Marie Joseph"));
		submit(fr.c_save);

		await waitFor(() =>
			expect(description(field(fr.organization_ends))).toContain(
				fr[`err_access_role_assignment_${code}`],
			),
		);
		expect(screen.queryByRole("alert")).toBeNull();
	});

	it("can't be given to the last administrator", async () => {
		serve({
			assignments: [own],
			refuse: () => problem(409, "access.role_assignment.last_admin"),
		});
		await open("role");
		await openDialog(changeOf("Marie Joseph"));
		submit(fr.c_save);

		expect((await alert()).textContent).toBe(
			fr.err_access_role_assignment_last_admin,
		);
	});
});

describe("a role assignment that someone else has just revoked", () => {
	it("leaves the list, and the focus goes to the list's title once the dialog closes", async () => {
		const assignments = [own];
		serve({
			assignments,
			refuse: () => {
				assignments.pop();
				return problem(409, "access.role_assignment.ended");
			},
		});
		const section = await open("role");
		await openDialog(changeOf("Marie Joseph"));
		submit(fr.c_save);
		expect((await alert()).textContent).toBe(
			fr.err_access_role_assignment_ended,
		);
		await waitFor(() =>
			expect(within(section).queryByRole("listitem")).toBeNull(),
		);

		submit(fr.c_cancel);
		await dialogClosed();
		expect(document.activeElement?.textContent).toBe(fr.roles_holders);
	});
});

describe("revoking a role", () => {
	it("says who loses it, where, then takes it out of the list", async () => {
		const changes = serve({
			assignments: [
				roleAssignment("Auditeur", {
					id: "dir",
					principal: directorPrincipal,
					unit: pv,
				}),
				own,
			],
		});
		const section = await open("role");
		await openDialog(revokeOf("Directrice d'agence"));
		const [text] = description(screen.getByRole("dialog"));
		for (const part of [
			fr.roles_revokePosition,
			"Directrice d'agence",
			fr.roles_position.replace("{code}", "DIR-PV").replace("{unit}", pv.name),
			"Auditeur",
			fr.roles_inUnit.replace("{unit}", pv.name),
		]) {
			expect(text).toContain(part);
		}
		// Enter alone does nothing: the focus starts on Cancel.
		expect(document.activeElement?.textContent).toBe(fr.c_cancel);
		submit(fr.roles_revoke);

		await dialogClosed();
		expect(changes).toEqual([["POST role-assignments/dir/revoke", null]]);
		expect(
			within(section).queryByRole("button", {
				name: revokeOf("Directrice d'agence"),
			}),
		).toBeNull();
		// Its button is gone: the list's title takes the focus.
		expect(document.activeElement?.textContent).toBe(fr.roles_holders);
	});

	it.each([
		["current", fr.roles_revokeUser],
		["future", fr.roles_revokeFuture],
	] as const)("of a person says what happens to a %s one", async (state, text) => {
		serve({ assignments: [{ ...own, state }] });
		await open("person");
		await openDialog(revokeOf("Auditeur"));

		expect(description(screen.getByRole("dialog"))[0]).toContain(text);
	});

	it("says why the last administrator stays", async () => {
		serve({
			assignments: [
				roleAssignment("Administrateur", {
					principal: { id: "marie", name: "Marie Joseph" },
				}),
			],
			refuse: () => problem(409, "access.role_assignment.last_admin"),
		});
		await open("administrator");
		await openDialog(revokeOf("Marie Joseph"));
		submit(fr.roles_revoke);

		expect((await alert()).textContent).toBe(
			fr.err_access_role_assignment_last_admin,
		);
		expect(
			screen.getByRole("button", { name: revokeOf("Marie Joseph") }),
		).toBeTruthy();
	});

	it("of one's own leaves the page to whoever may still read it", async () => {
		serve({
			assignments: [own],
			permissionsAfter: ["identity.users.read"],
		});
		await open("role");
		await openDialog(revokeOf("Marie Joseph"));
		submit(fr.roles_revoke);

		await screen.findByText(fr.forbidden_title);
		expect(screen.queryByRole("dialog")).toBeNull();
		expect(screen.queryByRole("link", { name: fr.nav_roles })).toBeNull();
	});
});

describe("the buttons of role assignments", () => {
	const buttons = (section: HTMLElement) =>
		within(section)
			.queryAllByRole("button")
			.map((button) => button.getAttribute("aria-label") ?? button.textContent);
	const ofPosition = roleAssignment("Responsable d'agence", {
		principal: directorPrincipal,
	});
	const past = roleAssignment("Lecteur", { id: "past", state: "past" });

	it("are for the person's own roles, not for those of a position nor the past ones", async () => {
		serve({ assignments: [own, ofPosition, past] });
		const section = await open("person");

		await waitFor(() =>
			expect(within(section).getAllByRole("link").length).toBeGreaterThan(1),
		);
		expect(buttons(section)).toEqual([
			fr.roles_assign,
			changeOf("Auditeur"),
			revokeOf("Auditeur"),
		]);
	});

	it("give no new role to someone deactivated, who keeps theirs", async () => {
		serve({
			assignments: [own],
			user: { ...marie, status: "deactivated", positions: [] },
		});

		expect(buttons(await open("person"))).toEqual([
			changeOf("Auditeur"),
			revokeOf("Auditeur"),
		]);
	});

	it.each([
		"role",
		"person",
		"position",
	] as const)("don't show on the page of a %s to whoever only reads", async (page) => {
		serve({
			assignments: [own, { ...ofPosition, role: own.role }],
			permissions: ["access.roles.read", "identity.users.read"],
		});

		expect(buttons(await open(page))).toEqual([]);
	});
});

describe("the dialog that gives a role", () => {
	itFollowsTheKeyboard(async () => {
		serve();
		await open("role");
		const opener = await openDialog(fr.roles_assignThis);
		fireEvent.click(dialog().getByRole("button", { name: fr.c_cancel }));
		await dialogClosed();
		return opener;
	});
});
