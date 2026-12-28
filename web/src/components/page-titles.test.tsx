import { cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "#/features/session/queries";
import type { User } from "#/features/users/queries";
import { renderApp } from "#/test/app";
import { json, problem, stubFetch } from "#/test/fetch";
import { role } from "#/test/roles";
import en from "../../messages/en.json";
import fr from "../../messages/fr.json";
import ht from "../../messages/ht.json";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

/** Every route of the app, and the message its title shows. */
const titles = {
	"/": "login_title",
	"/audit": "nav_audit",
	"/dashboard": "nav_dashboard",
	"/organization": "nav_organization",
	"/organization/import": "organization_import",
	"/roles": "nav_roles",
	"/roles/$roleId": "roles_role",
	"/settings": "nav_settings",
	"/users": "nav_users",
	"/users/$userId": "users_user",
} as const satisfies Record<string, keyof typeof fr>;

const user: CurrentUser = {
	id: "0193b0c4-5f1e-7a00-8000-000000000001",
	displayName: "Marie Joseph",
	email: null,
	locale: null,
	theme: null,
	tourCompleted: true,
	tenant: { displayName: "Unibank", accentColor: "#1d4ed8" },
	permissions: [
		"identity.me.manage",
		"tenancy.branding.read",
		"audit.read",
		"identity.users.read",
		"access.roles.read",
	],
};

const paul: User = {
	id: "0193b0c4-5f1e-7a00-8000-000000000002",
	displayName: "Paul Denis",
	email: null,
	status: "active",
	lastSignedInAt: null,
	invitation: null,
	positions: [],
};

const auditor = role("Auditeur");

/** The API for a signed-in user, or for a visitor. `branding` answers the settings page. */
const serve = (signedIn: boolean, branding = () => json(200, user.tenant)) =>
	stubFetch(({ path }) => {
		if (path === "/bff/user") {
			return signedIn ? json(200, user) : problem(401, "http.unauthorized");
		}
		if (path === "/api/v1/tenant/branding") return branding();
		if (path === `/api/v1/users/${paul.id}`) return json(200, paul);
		if (path === `/api/v1/access/roles/${auditor.id}`) {
			return json(200, auditor);
		}
		return json(200, { items: [], nextCursor: null });
	});

// The first render compiles the route chunks, which can take longer than waitFor's default second.
const showsTitle = (title: string) =>
	waitFor(() => expect(document.title).toBe(`${title} · SGC`), {
		timeout: 5000,
	});

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
	document.title = "SGC";
});

describe("the page titles", () => {
	it("cover every route", async () => {
		serve(false);
		const { router } = renderApp("/");
		await showsTitle(fr.login_title);

		expect(
			Object.keys(router.routesByPath)
				.map((path) => path.replace(/(.)\/$/, "$1"))
				.sort(),
		).toEqual(Object.keys(titles).sort());
	});

	it.each([
		["fr", fr],
		["ht", ht],
		["en", en],
	] as const)("tell the pages apart, in %s", (_, messages) => {
		const names = [...Object.values(titles), "notFound_title"] as const;
		expect(new Set(names.map((key) => messages[key])).size).toBe(names.length);
	});

	it.each(Object.entries(titles))("name %s", async (route, key) => {
		serve(route !== "/");
		renderApp(route.replace("$userId", paul.id).replace("$roleId", auditor.id));

		await showsTitle(fr[key]);
	});

	it("are in the page's language", async () => {
		serve(true);
		renderApp("/ht/settings");

		await showsTitle(ht.nav_settings);
	});

	it("follow the navigation", async () => {
		serve(true);
		renderApp("/dashboard");
		await showsTitle(fr.nav_dashboard);

		fireEvent.click(screen.getByRole("link", { name: fr.nav_audit }));

		await showsTitle(fr.nav_audit);
	});

	it("name an address no page has", async () => {
		serve(false);
		renderApp("/en/nowhere");

		await showsTitle(en.notFound_title);
	});

	it("name the page whose data can't be loaded", async () => {
		serve(true, () => problem(404, "http.not_found"));
		renderApp("/settings");

		await screen.findByText(fr.page_errorTitle, {}, { timeout: 5000 });
		expect(document.title).toBe(`${fr.nav_settings} · SGC`);
	});

	it("say that the session can't be loaded", async () => {
		stubFetch(() => problem(404, "tenancy.tenant.not_found"));
		renderApp("/dashboard");

		await showsTitle(fr.session_error_title);
	});
});
