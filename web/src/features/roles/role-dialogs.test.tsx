import {
	act,
	cleanup,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { Permission } from "#/features/session/permissions";
import { sessionKeys } from "#/features/session/queries";
import { currentUrl, renderApp } from "#/test/app";
import {
	description,
	dialogClosed,
	field,
	itFollowsTheKeyboard,
	openDialog,
	submit,
	type,
} from "#/test/dialog";
import { json, later, problem, stubFetch } from "#/test/fetch";
import { signedIn } from "#/test/org-chart";
import { administrator, catalog, role } from "#/test/roles";
import fr from "../../../messages/fr.json";
import type { Role } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const admin: Permission[] = [
	"access.roles.read",
	"access.roles.manage",
	"identity.users.read",
];
const auditor = role("Auditeur", ["audit.read"], {
	description: "Consulte tout.",
});

/**
 * The API with these roles, each with a version that every change moves on. The signed-in user holds `mine`, when it's one of them.
 * `refuse` answers a change instead, when it returns something. `changes` keeps what it was asked to change, in order.
 */
function serve({
	roles = [administrator, auditor],
	permissions = admin,
	mine,
	refuse = () => undefined,
}: {
	roles?: Role[];
	permissions?: Permission[];
	mine?: string;
	refuse?: () => Response | Promise<Response> | undefined;
} = {}) {
	const stored = new Map(roles.map((each) => [each.id, each]));
	const changes: [method: string, path: string, body?: unknown][] = [];
	const reads: string[] = [];
	const change = (id: string, fields: Partial<Role>) => {
		const before = stored.get(id) as Role;
		const version = String(Number(before.version) + 1);
		stored.set(id, { ...before, ...fields, version });
		return stored.get(id);
	};
	stubFetch(async ({ method, path, request }) => {
		const { pathname } = new URL(path, "http://sgc.test");
		const id = decodeURIComponent(pathname.split("/").at(-1) ?? "");
		const found = stored.get(id);
		if (method !== "GET") {
			const text = await request.text();
			const body = text ? JSON.parse(text) : undefined;
			changes.push(body ? [method, pathname, body] : [method, pathname]);
			const refusal = await refuse();
			if (refusal) return refusal;
			if (method === "POST") {
				const created = role(body.name, [], body);
				stored.set(created.id, created);
				return json(201, created);
			}
			if (!found) return problem(404, "access.role.not_found");
			if (method === "DELETE") {
				stored.delete(id);
				return new Response(null, { status: 204 });
			}
			const { version, ...fields } = body;
			return version === found.version
				? json(200, change(id, fields))
				: problem(409, "access.role.concurrent_change");
		}
		if (pathname === "/bff/user") {
			const held = mine && stored.get(mine)?.permissions;
			return json(200, signedIn((held as Permission[]) || permissions));
		}
		if (pathname === "/api/v1/access/role-assignments") {
			return json(200, { items: [], nextCursor: null });
		}
		reads.push(pathname);
		if (pathname === "/api/v1/access/permissions") {
			return json(200, { items: catalog });
		}
		if (pathname === "/api/v1/access/roles") {
			return json(200, { items: [...stored.values()], nextCursor: null });
		}
		return found ? json(200, found) : problem(404, "access.role.not_found");
	});
	return { changes, reads, change, stored };
}

const path = "/api/v1/access/roles";
const page = (name: string) => screen.findByRole("heading", { level: 2, name });
const dialog = () => within(screen.getByRole("dialog"));
const box = (label: string) =>
	screen.getByRole<HTMLInputElement>("checkbox", { name: label });
const tick = (label: string) => fireEvent.click(box(label));
const ticked = () =>
	screen
		.getAllByRole<HTMLInputElement>("checkbox")
		.filter(({ checked }) => checked)
		.map(({ id }) => id);
const alert = () => screen.findByRole("alert");
/** `text` with its placeholders filled in. */
const fill = (text: string, values: Record<string, string>) =>
	text.replace(/\{(\w+)\}/g, (_, name) => values[name]);

const openCreate = async () => {
	renderApp("/roles");
	await screen.findByRole("link", { name: "Auditeur" });
	return openDialog(fr.roles_create);
};
const openEdit = async (shown = auditor) => {
	const app = renderApp(`/roles/${shown.id}`);
	await page(shown.name);
	await openDialog(fr.c_edit);
	return app;
};

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("creating a role", () => {
	it("sends its name, what it's for and its permissions, then shows its page", async () => {
		const { changes } = serve();
		await openCreate();
		type(fr.roles_name, " Responsable d'agence ");
		type(fr.roles_description, " Suit son agence. ");
		tick(fr.permission_organization_assignments_manage);
		tick(fr.permission_identity_users_read);
		submit(fr.roles_createSubmit);

		const name = await page("Responsable d'agence");
		expect(currentUrl()).toBe("/roles/responsable-d'agence");
		expect(screen.queryByRole("dialog")).toBeNull();
		// The dialog is gone, with its button: a screen reader reads which role it is.
		await waitFor(() => expect(document.activeElement).toBe(name));
		expect(changes).toEqual([
			[
				"POST",
				path,
				{
					name: "Responsable d'agence",
					description: "Suit son agence.",
					permissions: [
						"organization.assignments.manage",
						"identity.users.read",
					],
				},
			],
		]);
	});

	it("offers every permission that a role can give, by module, none ticked", async () => {
		serve();
		await openCreate();

		expect(ticked()).toEqual([]);
		expect(
			screen
				.getAllByRole("group")
				.map(({ firstElementChild }) => [firstElementChild?.textContent]),
		).toEqual(
			[
				fr.roles_permissions,
				fr.permissionModule_organization,
				fr.permissionModule_identity,
				fr.permissionModule_access,
				fr.permissionModule_audit,
				fr.permissionModule_tenancy,
			].map((name) => [name]),
		);
		// Those that every user holds aren't there: `organization.read` and the like.
		expect(screen.getAllByRole("checkbox").map(({ id }) => id)).toHaveLength(
			catalog.filter(({ reach }) => reach !== "everyUser").length,
		);
		expect(
			description(box(fr.permission_organization_structure_manage)),
		).toEqual([
			fr.roles_byUnit,
			fr.permission_organization_structure_manage_desc,
		]);
		expect(description(box(fr.permission_audit_read))).toEqual([
			fr.roles_everywhere,
			fr.permission_audit_read_desc,
		]);
	});

	it("takes a role that gives nothing yet, and has no description", async () => {
		const { changes } = serve();
		await openCreate();
		type(fr.roles_name, "Lecteur");
		submit(fr.roles_createSubmit);

		await page("Lecteur");
		expect(changes[0][2]).toEqual({
			name: "Lecteur",
			description: "",
			permissions: [],
		});
	});

	it("says what is missing or too long, and sends nothing", async () => {
		const { changes } = serve();
		await openCreate();
		type(fr.roles_description, "x".repeat(501));
		submit(fr.roles_createSubmit);

		await waitFor(() =>
			expect(description(field(fr.roles_name))).toEqual([
				fr.err_validation_required,
			]),
		);
		expect(description(field(fr.roles_description))).toEqual([
			fr.roles_descriptionHint,
			fr.err_validation_length,
		]);
		await waitFor(() =>
			expect(document.activeElement).toBe(field(fr.roles_name)),
		);
		expect(changes).toEqual([]);
	});

	it("says next to the name that it's taken, keeps the rest, and can be sent again", async () => {
		let taken = true;
		const { changes } = serve({
			refuse: () =>
				taken ? problem(409, "access.role.name_taken") : undefined,
		});
		await openCreate();
		type(fr.roles_name, "Contrôle");
		tick(fr.permission_audit_read);
		submit(fr.roles_createSubmit);

		await waitFor(() =>
			expect(description(field(fr.roles_name))).toEqual([
				fr.err_access_role_name_taken,
			]),
		);
		await waitFor(() =>
			expect(document.activeElement).toBe(field(fr.roles_name)),
		);
		expect(screen.queryByRole("alert")).toBeNull();
		expect(ticked()).toEqual(["audit.read"]);

		// As it is: the other role may be gone since.
		submit(fr.roles_createSubmit);
		await waitFor(() => expect(changes).toHaveLength(2));
		await waitFor(() =>
			expect(description(field(fr.roles_name))).toEqual([
				fr.err_access_role_name_taken,
			]),
		);
		taken = false;
		submit(fr.roles_createSubmit);
		await page("Contrôle");
		expect(changes).toHaveLength(3);
	});

	it("shows why the last try was refused, not the one before", async () => {
		const answers = [
			problem(409, "access.role.has_assignments"),
			problem(409, "access.role.name_taken"),
		];
		serve({ refuse: () => answers.shift() });
		await openCreate();
		type(fr.roles_name, "Contrôle");
		submit(fr.roles_createSubmit);
		await alert();

		submit(fr.roles_createSubmit);
		await waitFor(() =>
			expect(description(field(fr.roles_name))).toEqual([
				fr.err_access_role_name_taken,
			]),
		);
		expect(screen.queryByRole("alert")).toBeNull();
	});

	it("closes at once, before the role's page has loaded: a second click would create another", async () => {
		serve();
		const answer = globalThis.fetch;
		let show = () => {};
		vi.stubGlobal("fetch", async (request: Request) => {
			if (request.method === "GET" && request.url.endsWith("/lecteur")) {
				await new Promise<void>((resolve) => {
					show = resolve;
				});
			}
			return answer(request);
		});
		await openCreate();
		type(fr.roles_name, "Lecteur");
		submit(fr.roles_createSubmit);

		await dialogClosed();
		screen.getByRole("button", { name: fr.roles_create });
		show();
		await page("Lecteur");
	});

	it.each([
		[
			"a refusal of the whole",
			problem(403, "authorization.permission_missing"),
			fr.err_authorization_permission_missing,
		],
		[
			"a permission that the API doesn't know any more",
			problem(400, "validation.failed", {
				errors: { "permissions[0]": ["access.role.permission_unknown"] },
			}),
			fr.err_validation_failed,
		],
	])("says under the form %s", async (_, answer, message) => {
		serve({ refuse: () => answer.clone() });
		await openCreate();
		type(fr.roles_name, "Contrôle");
		tick(fr.permission_audit_read);
		submit(fr.roles_createSubmit);

		expect((await alert()).textContent).toBe(message);
		expect(field(fr.roles_name).getAttribute("aria-invalid")).toBe("false");
	});

	it("says that the permissions can't be read, and asks for them again, without losing what was typed", async () => {
		const { changes } = serve();
		const answer = globalThis.fetch;
		let down = true;
		vi.stubGlobal("fetch", (request: Request) =>
			down && request.url.endsWith("/permissions")
				? later(problem(400, "http.bad_request"))
				: answer(request),
		);
		await openCreate();
		type(fr.roles_name, "Contrôle");

		expect((await alert()).textContent).toContain(fr.err_http_bad_request);
		expect(screen.queryAllByRole("checkbox")).toEqual([]);
		down = false;
		submit(fr.c_retry);
		fireEvent.click(
			await screen.findByRole("checkbox", { name: fr.permission_audit_read }),
		);
		submit(fr.roles_createSubmit);

		await page("Contrôle");
		expect(changes[0][2]).toMatchObject({
			name: "Contrôle",
			permissions: ["audit.read"],
		});
	});

	it("isn't offered to a user who only reads the roles", async () => {
		serve({ permissions: ["access.roles.read"] });
		renderApp("/roles");
		await screen.findByRole("link", { name: "Auditeur" });

		expect(screen.queryByRole("button", { name: fr.roles_create })).toBeNull();
	});
});

describe("a permission that needs another", () => {
	const note = (needed: string) => fill(fr.roles_needs, { permission: needed });
	const notes = () =>
		dialog()
			.getAllByRole("status")
			.map(({ textContent }) => textContent)
			.filter((text) => text !== "");

	it("says so while the other isn't ticked, and nothing is ticked for the user", async () => {
		serve();
		await openCreate();
		expect(notes()).toEqual([]);

		tick(fr.permission_identity_users_manage);
		expect(notes()).toEqual([note(fr.permission_identity_users_read)]);
		// A screen reader reads it with the box too.
		expect(description(box(fr.permission_identity_users_manage)).at(-1)).toBe(
			note(fr.permission_identity_users_read),
		);
		expect(ticked()).toEqual(["identity.users.manage"]);

		tick(fr.permission_identity_users_read);
		expect(notes()).toEqual([]);
		tick(fr.permission_identity_users_read);
		expect(notes()).toHaveLength(1);
		tick(fr.permission_identity_users_manage);
		expect(notes()).toEqual([]);
	});

	it("doesn't keep the role from being saved", async () => {
		const { changes } = serve();
		await openCreate();
		type(fr.roles_name, "Contrôle");
		tick(fr.permission_audit_verify);
		submit(fr.roles_createSubmit);

		await page("Contrôle");
		expect(changes[0][2]).toMatchObject({ permissions: ["audit.verify"] });
	});
});

describe("changing a role", () => {
	it("starts from what it is, and shows it changed", async () => {
		const { changes } = serve();
		await openEdit();
		screen.getByRole("dialog", {
			name: fill(fr.roles_editTitle, { name: "Auditeur" }),
		});
		expect(field(fr.roles_name).value).toBe("Auditeur");
		expect(field(fr.roles_description).value).toBe("Consulte tout.");
		expect(ticked()).toEqual(["audit.read"]);

		type(fr.roles_name, "Contrôle interne");
		tick(fr.permission_audit_read);
		tick(fr.permission_identity_users_read);
		submit(fr.c_save);

		await dialogClosed();
		// The page has the role as it is now before the dialog closes.
		screen.getByRole("heading", { level: 2, name: "Contrôle interne" });
		screen.getByText(fr.permission_identity_users_read);
		expect(screen.queryByText(fr.permission_audit_read)).toBeNull();
		expect(changes).toEqual([
			[
				"PUT",
				`${path}/auditeur`,
				{
					name: "Contrôle interne",
					description: "Consulte tout.",
					permissions: ["identity.users.read"],
					version: "1",
				},
			],
		]);
		await waitFor(() =>
			expect(document.activeElement).toBe(
				screen.getByRole("button", { name: fr.c_edit }),
			),
		);
	});

	it("is refused when someone else changed the role first, every time, until the dialog opens again", async () => {
		const { changes, change, stored } = serve();
		await openEdit();
		change("auditeur", { permissions: ["audit.read", "audit.verify"] });
		type(fr.roles_name, "Contrôle interne");
		submit(fr.c_save);

		expect((await alert()).textContent).toBe(
			fr.err_access_role_concurrent_change,
		);
		// The page behind has the current role by now: the dialog still sends the version that it started from.
		await screen.findByText(fr.permission_audit_verify, { selector: "li *" });
		submit(fr.c_save);
		await waitFor(() => expect(changes).toHaveLength(2));
		expect((await alert()).textContent).toBe(
			fr.err_access_role_concurrent_change,
		);
		expect(changes.map(([, , body]) => (body as Role).version)).toEqual([
			"1",
			"1",
		]);

		submit(fr.c_cancel);
		await dialogClosed();
		await openDialog(fr.c_edit);
		expect(ticked()).toEqual(["audit.read", "audit.verify"]);
		type(fr.roles_name, "Contrôle interne");
		submit(fr.c_save);
		await dialogClosed();
		expect(stored.get("auditeur")).toMatchObject({
			name: "Contrôle interne",
			permissions: ["audit.read", "audit.verify"],
		});
	});

	it("leaves the administrator role its permissions, and says why", async () => {
		const { changes } = serve();
		await openEdit(administrator);

		dialog().getByText(fr.roles_builtInNote);
		expect(screen.queryAllByRole("checkbox")).toEqual([]);
		type(fr.roles_name, "Direction");
		submit(fr.c_save);

		await dialogClosed();
		expect(changes[0][2]).toEqual({
			name: "Direction",
			description: administrator.description,
			permissions: administrator.permissions,
			version: "1",
		});
	});

	it("changes at once what the user may do, when they hold the role", async () => {
		const held = role("Gestion", admin);
		serve({ roles: [administrator, held], mine: "gestion" });
		await openEdit(held);
		const menu = within(screen.getByRole("navigation"));
		menu.getByRole("link", { name: fr.nav_users });
		tick(fr.permission_identity_users_read);
		tick(fr.permission_audit_read);
		submit(fr.c_save);

		await dialogClosed();
		menu.getByRole("link", { name: fr.nav_audit });
		expect(menu.queryByRole("link", { name: fr.nav_users })).toBeNull();
	});

	it("keeps what's typed when someone else changes what the user may do", async () => {
		const held = role("Gestion", admin);
		const { change } = serve({ roles: [auditor, held], mine: "gestion" });
		const { queryClient } = await openEdit();
		type(fr.roles_name, "Contrôle interne");
		tick(fr.permission_audit_verify);

		change("gestion", { permissions: [...admin, "audit.read"] });
		await act(() =>
			queryClient.refetchQueries({ queryKey: sessionKeys.user() }),
		);

		await within(screen.getByRole("navigation")).findByRole("link", {
			name: fr.nav_audit,
		});
		expect(field(fr.roles_name).value).toBe("Contrôle interne");
		expect(ticked()).toEqual(["audit.read", "audit.verify"]);
	});

	it("leads to a page that says so, when the user can't see the roles any more", async () => {
		const held = role("Gestion", admin);
		serve({ roles: [administrator, held], mine: "gestion" });
		await openEdit(held);
		tick(fr.permission_access_roles_read);
		submit(fr.c_save);

		await screen.findByText(fr.forbidden_title);
		expect(screen.queryByRole("dialog")).toBeNull();
		expect(screen.queryByText("Gestion")).toBeNull();
	});

	it("isn't offered, nor is deleting, to a user who only reads the roles", async () => {
		serve({ permissions: ["access.roles.read"] });
		renderApp("/roles/auditeur");
		await page("Auditeur");
		// The buttons load after the page: once their code is there, they would show.
		await act(() => import("./RoleActions"));

		expect(screen.queryByRole("button", { name: fr.c_edit })).toBeNull();
		expect(screen.queryByRole("button", { name: fr.c_delete })).toBeNull();
	});
});

describe("deleting a role", () => {
	const openDelete = async () => {
		const app = renderApp("/roles");
		fireEvent.click(await screen.findByRole("link", { name: "Auditeur" }));
		await page("Auditeur");
		await openDialog(fr.c_delete);
		return app;
	};

	it("says what it does, then leads to the list, without the role", async () => {
		const { changes, reads } = serve();
		const { router } = await openDelete();
		const asked = screen.getByRole("dialog", {
			name: fill(fr.roles_deleteTitle, { name: "Auditeur" }),
		});
		expect(description(asked)).toEqual([fr.roles_deleteText]);
		reads.length = 0;
		submit(fr.c_delete);

		await screen.findByRole("link", { name: "Administrateur" });
		expect(currentUrl()).toBe("/roles");
		expect(screen.queryByText("Auditeur")).toBeNull();
		expect(changes).toEqual([["DELETE", `${path}/auditeur`]]);
		// Nobody asks for a role that's gone.
		expect(reads).not.toContain(`${path}/auditeur`);

		// The list took the place of its page: Back doesn't lead there.
		act(() => window.history.back());
		await new Promise((resolve) => setTimeout(resolve, 50));
		expect(currentUrl()).toBe("/roles");

		// Nor does the page show what it had, for whoever finds its address again.
		await router.navigate({
			to: "/roles/$roleId",
			params: { roleId: "auditeur" },
		});
		await screen.findByText(fr.err_access_role_not_found);
	});

	it("says why the API refuses, such as for a role that was assigned, and changes nothing", async () => {
		serve({
			refuse: () => later(problem(409, "access.role.has_assignments")),
		});
		await openDelete();
		submit(fr.c_delete);

		expect((await alert()).textContent).toBe(
			fr.err_access_role_has_assignments,
		);
		submit(fr.c_cancel);
		await dialogClosed();
		await page("Auditeur");
		expect(currentUrl()).toBe("/roles/auditeur");
	});

	it("isn't offered for the administrator role", async () => {
		serve();
		renderApp("/roles/administrateur");
		await page("Administrateur");

		await screen.findByRole("button", { name: fr.c_edit });
		expect(screen.queryByRole("button", { name: fr.c_delete })).toBeNull();
	});
});

describe("the dialog of a role", () => {
	itFollowsTheKeyboard(async () => {
		serve();
		renderApp("/roles/auditeur");
		await page("Auditeur");
		// Its form is loaded by now, unless this is the first test to run.
		const opener = await openDialog(fr.c_edit);
		submit(fr.c_cancel);
		await dialogClosed();
		return opener;
	});
});
