import { cleanup, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { renderApp } from "#/test/app";
import { json, problem, stubFetch } from "#/test/fetch";
import { signedIn } from "#/test/org-chart";
import { administrator, catalog, role } from "#/test/roles";
import en from "../../../messages/en.json";
import fr from "../../../messages/fr.json";
import type { Role } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const serve = (answer: () => Response) =>
	stubFetch(({ path }) => {
		if (path === "/bff/user") {
			return json(200, signedIn(["access.roles.read"]));
		}
		if (path.startsWith("/api/v1/access/role-assignments")) {
			return json(200, { items: [], nextCursor: null });
		}
		return path === "/api/v1/access/permissions"
			? json(200, { items: catalog })
			: answer();
	});

const open = async (shown: Role, prefix = "") => {
	serve(() => json(200, shown));
	renderApp(`${prefix}/roles/${shown.id}`);
	return screen.findByRole(
		"heading",
		{ level: 2, name: shown.name },
		{ timeout: 5000 },
	);
};
/** The page's text, no-break spaces included, which `getByText` would take for spaces. */
const text = () => screen.getByRole("main").textContent;
/** The permissions as they show: each module's name, then its permissions' texts. */
const groups = (): [string | null, (string | null)[][]][] =>
	screen.getAllByRole("heading", { level: 4 }).map(({ textContent }) => [
		textContent,
		within(screen.getByRole("region", { name: textContent ?? "" }))
			.getAllByRole("listitem")
			.map((item) =>
				[...item.querySelectorAll("span, p")].map((text) => text.textContent),
			),
	]);

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("a role's page", () => {
	it("shows what it's for, and its permissions by module, with the reach of each", async () => {
		const title = await open(
			role(
				"Responsable d'agence",
				["identity.users.read", "organization.assignments.manage"],
				{ description: "Suit les affectations de son agence." },
			),
		);

		screen.getByText("Suit les affectations de son agence.");
		expect(text()).toContain(fr.roles_reachNote);
		expect(groups()).toEqual([
			[
				fr.permissionModule_organization,
				[
					[
						fr.permission_organization_assignments_manage,
						fr.roles_byUnit,
						fr.permission_organization_assignments_manage_desc,
					],
				],
			],
			[
				fr.permissionModule_identity,
				[
					[
						fr.permission_identity_users_read,
						fr.roles_everywhere,
						fr.permission_identity_users_read_desc,
					],
				],
			],
		]);
		expect(text()).not.toContain(fr.roles_builtInNote);
		expect(text()).not.toContain(fr.roles_noPermissionNote);
		expect(
			screen.getByRole("link", { name: fr.roles_all }).getAttribute("href"),
		).toBe("/roles");
		// The page was opened by its address: the reading starts at its top, as everywhere.
		expect(document.activeElement).not.toBe(title);
	});

	it("says why the administrator role's permissions are what they are, and shows them all", async () => {
		await open(administrator);

		expect(text()).toContain(fr.roles_builtInNote);
		expect(groups().flatMap(([, permissions]) => permissions)).toHaveLength(11);
	});

	it("says that a role gives nothing yet", async () => {
		await open(role("Lecteur"));

		expect(text()).toContain(fr.roles_noPermissionNote);
		expect(text()).not.toContain(fr.roles_reachNote);
		expect(screen.queryAllByRole("heading", { level: 4 })).toEqual([]);
	});

	it("is in the page's language", async () => {
		await open(role("Auditor", ["audit.read"]), "/en");

		expect(groups()).toEqual([
			[
				en.permissionModule_audit,
				[
					[
						en.permission_audit_read,
						en.roles_everywhere,
						en.permission_audit_read_desc,
					],
				],
			],
		]);
	});

	it("says that there's no such role", async () => {
		serve(() => problem(404, "access.role.not_found"));
		renderApp("/roles/lecteur");

		await screen.findByText(
			fr.err_access_role_not_found,
			{},
			{ timeout: 5000 },
		);
	});
});
