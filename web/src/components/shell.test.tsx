import {
	act,
	cleanup,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import {
	type CurrentUser,
	sessionKeys,
	type UpdatePreferencesRequest,
} from "#/features/session/queries";
import { nearBlack } from "#/lib/contrast";
import { assignLocation } from "#/lib/navigate";
import { currentUrl, renderApp } from "#/test/app";
import { itFollowsTheKeyboard } from "#/test/dialog";
import { json, problem, stubFetch } from "#/test/fetch";
import en from "../../messages/en.json";
import fr from "../../messages/fr.json";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const user: CurrentUser = {
	id: "0193b0c4-5f1e-7a00-8000-000000000001",
	displayName: "Marie Joseph",
	email: "marie@example.org",
	locale: null,
	theme: null,
	tourCompleted: true,
	tenant: { displayName: "Unibank", accentColor: "#1d4ed8" },
	permissions: ["identity.me.manage", "tenancy.branding.read", "audit.read"],
};

/**
 * The BFF and the preferences endpoint for `signedIn`: a saved preference shows in the next `GET /bff/user`.
 * `save` answers the PATCH, 204 by default.
 */
function serve(
	signedIn: Partial<CurrentUser> = {},
	save: () => Response | Promise<Response> = () =>
		new Response(null, { status: 204 }),
) {
	let current: CurrentUser = { ...user, ...signedIn };
	const saved: UpdatePreferencesRequest[] = [];
	stubFetch(async ({ method, path, request }) => {
		if (method === "PATCH" && path === "/api/v1/me/preferences") {
			const preferences: UpdatePreferencesRequest = await request.json();
			saved.push(preferences);
			const response = await save();
			if (response.ok) current = { ...current, ...preferences } as CurrentUser;
			return response;
		}
		if (path === "/bff/user") return json(200, current);
		if (path.startsWith("/api/v1/audit/entries")) {
			return json(200, { items: [], nextCursor: null });
		}
		if (path === "/api/v1/tenant/branding") return json(200, current.tenant);
		return problem(404, "http.not_found");
	});
	return saved;
}

// The first render compiles the route chunks, which can take longer than findByRole's default second.
const shell = () => screen.findByRole("navigation");

const isDark = () => document.documentElement.classList.contains("dark");

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	vi.clearAllMocks();
	localStorage.clear();
	document.documentElement.classList.remove("dark");
	window.history.replaceState(null, "", "/");
});

describe("the shell", () => {
	it("shows the organization and the signed-in user", async () => {
		serve();
		// On Settings, the organization's name shows in the SideBar only.
		renderApp("/settings");
		await shell();

		expect(screen.getByText("Unibank")).toBeDefined();
		expect(screen.getByText("Marie Joseph")).toBeDefined();
		expect(screen.getByText("marie@example.org")).toBeDefined();
		expect(screen.getByText("MJ")).toBeDefined();
	});

	it("doesn't show the email twice when it's also the name", async () => {
		serve({ displayName: "marie@example.org" });
		renderApp("/dashboard");
		await shell();

		expect(screen.getAllByText("marie@example.org")).toHaveLength(1);
		expect(screen.getByText("M")).toBeDefined();
	});

	it("offers its pages, and marks the current one", async () => {
		serve();
		const { router } = renderApp("/dashboard");
		const nav = await shell();

		const links = within(nav).getAllByRole("link");
		expect(links.map((link) => link.textContent)).toEqual([
			fr.nav_dashboard,
			fr.nav_organization,
			fr.nav_audit,
			fr.nav_settings,
		]);
		expect(links.map((link) => link.getAttribute("aria-current"))).toEqual([
			"page",
			null,
			null,
			null,
		]);

		fireEvent.click(links[2]);

		await waitFor(() => expect(currentUrl()).toBe("/audit"));
		expect(router.state.location.pathname).toBe("/audit");
		await waitFor(() =>
			expect(links[2].getAttribute("aria-current")).toBe("page"),
		);
		expect(links[0].getAttribute("aria-current")).toBeNull();
		expect(screen.getAllByRole("heading", { level: 1 })[0].textContent).toBe(
			fr.nav_audit,
		);
		// The page has loaded: its request would otherwise go out during a later test.
		await screen.findByText(fr.audit_empty);
	});

	it("hides the audit log from a user who can't read it, in the nav and the tour", async () => {
		serve({
			permissions: ["identity.me.manage", "tenancy.branding.read"],
			tourCompleted: false,
		});
		renderApp("/dashboard");
		const nav = await shell();

		expect(
			within(nav)
				.getAllByRole("link")
				.map((link) => link.textContent),
		).toEqual([fr.nav_dashboard, fr.nav_organization, fr.nav_settings]);
		expect(document.body.textContent).toContain(
			fr.tour_progress.replace("{step}", "1").replace("{total}", "3"),
		);
		fireEvent.click(screen.getByRole("button", { name: fr.tour_next }));
		await screen.findByText(fr.tour_settings_title);
	});

	it("offers an administrator every page", async () => {
		serve({
			permissions: ["audit.read", "identity.users.read", "access.roles.read"],
		});
		renderApp("/dashboard");

		expect(
			within(await shell())
				.getAllByRole("link")
				.map((link) => [link.textContent, link.getAttribute("href")]),
		).toEqual([
			[fr.nav_dashboard, "/dashboard"],
			[fr.nav_organization, "/organization"],
			[fr.nav_users, "/users"],
			[fr.nav_roles, "/roles"],
			[fr.nav_audit, "/audit"],
			[fr.nav_settings, "/settings"],
		]);
	});

	it("is in the page's language, footer and buttons included", async () => {
		serve();
		renderApp("/en/dashboard");
		await shell();

		expect(document.body.textContent).toContain(
			en.footer_credit
				.replace("{company}", "Konbitèk")
				.replace("{year}", String(new Date().getFullYear())),
		);
		screen.getByRole("button", { name: en.nav_openMenu });
		screen.getByRole("button", { name: en.nav_closeMenu });
		screen.getByRole("button", { name: en.theme_switchToDark });
	});
});

describe("the pages", () => {
	it("welcomes the user to their organization on the dashboard, below the TopBar's h1", async () => {
		serve();
		renderApp("/dashboard");
		await shell();

		const welcome = screen.getByRole("heading", {
			level: 2,
			name: fr.dashboard_welcome.replace("{name}", "Marie Joseph"),
		});
		expect(welcome.previousElementSibling?.textContent).toBe("Unibank");
		expect(
			screen.getAllByRole("heading", { level: 1 }).map((h) => h.textContent),
		).toEqual([fr.nav_dashboard]);
	});

	it("says a page doesn't exist, in the page's language, with a way home", async () => {
		const sent = stubFetch(() => problem(404, "http.not_found"));
		renderApp("/en/nowhere");

		await screen.findByRole("heading", { level: 1, name: en.notFound_title });
		screen.getByText(en.notFound_desc);
		const home = screen.getByRole("link", { name: en.notFound_home });
		expect(home.getAttribute("href")).toBe("/en/");
		expect(screen.queryByRole("navigation")).toBeNull();
		expect(sent).toEqual([]);
	});
});

describe("a page the user may not open", () => {
	// Every page of the shell that asks for a permission, and that permission alone.
	const guarded = {
		"/audit": "audit.read",
		"/organization/import": "organization.import",
		"/roles": "access.roles.read",
		"/roles/$roleId": "access.roles.read",
		"/users": "identity.users.read",
		"/users/$userId": "identity.users.read",
	};
	const addressOf = (route: string) =>
		route.replace("$userId", user.id).replace("$roleId", user.id);
	const denied = () => screen.findByText(fr.forbidden_title);

	it.each(
		Object.keys(guarded),
	)("says that access is denied, inside the shell (%s)", async (route) => {
		const path = addressOf(route);
		const sent = stubFetch(() => json(200, { ...user, permissions: [] }));
		renderApp(path);

		await denied();
		screen.getByText(fr.forbidden_desc);
		await shell();
		// The address stays, and the page's data isn't asked for.
		expect(currentUrl()).toBe(path);
		expect(sent.map((request) => request.path)).toEqual(["/bff/user"]);

		fireEvent.click(screen.getByRole("link", { name: fr.notFound_home }));
		await waitFor(() => expect(currentUrl()).toBe("/dashboard"));
		expect(screen.queryByText(fr.forbidden_title)).toBeNull();
	});

	it.each(
		Object.entries(guarded),
	)("opens with its permission alone (%s, %s)", async (route, permission) => {
		const path = addressOf(route);
		serve({ permissions: [permission] });
		renderApp(path);
		await shell();

		expect(currentUrl()).toBe(path);
		expect(screen.queryByText(fr.forbidden_title)).toBeNull();
	});

	it("leaves a user without a role the dashboard, the organization and the settings", async () => {
		serve({ permissions: [] });
		const { router } = renderApp("/organization");
		const nav = await shell();

		const offered = within(nav)
			.getAllByRole("link")
			.map((link) => link.getAttribute("href"));
		expect(offered).toEqual(["/dashboard", "/organization", "/settings"]);
		expect(screen.queryByText(fr.forbidden_title)).toBeNull();
		// Each other page of the shell is guarded.
		const pages = Object.values(router.routesById)
			.filter((route) => route.id.startsWith("/_main/"))
			.map((route) => route.fullPath.replace(/\/$/, ""));
		expect(pages.sort()).toEqual([...offered, ...Object.keys(guarded)].sort());
	});

	it("follows what the user may do, when someone else changes it while the app is open", async () => {
		let permissions = ["audit.read"];
		stubFetch(({ path }) =>
			json(
				200,
				path === "/bff/user"
					? { ...user, permissions }
					: { items: [], nextCursor: null },
			),
		);
		const { queryClient } = renderApp("/audit");
		const opened = () => screen.findByText(fr.audit_empty);
		const change = (next: string[]) => {
			permissions = next;
			// As the window does when it takes the focus back, a minute later.
			return act(() =>
				queryClient.refetchQueries({ queryKey: sessionKeys.user() }),
			);
		};
		await shell();
		await opened();

		await change([]);
		await denied();
		expect(currentUrl()).toBe("/audit");

		await change(["audit.read"]);
		await opened();
		expect(screen.queryByText(fr.forbidden_title)).toBeNull();
	});

	it("is also one that the API refuses", async () => {
		stubFetch(({ path }) =>
			path === "/bff/user"
				? json(200, user)
				: problem(403, "authorization.permission_missing"),
		);
		renderApp("/settings");

		await denied();
		expect(screen.queryByText(fr.page_errorTitle)).toBeNull();
	});
});

describe("the organization's accent", () => {
	const themed = () => document.querySelector<HTMLElement>(".tenant-accent");

	it("colors the whole shell, with near-black text on a light accent", async () => {
		serve({ tenant: { displayName: "Unibank", accentColor: "#F59E0B" } });
		renderApp("/dashboard");
		const nav = await shell();

		const root = themed();
		expect(root?.contains(nav)).toBe(true);
		expect(root?.contains(screen.getByRole("banner"))).toBe(true);
		expect(root?.style.getPropertyValue("--tenant-accent")).toBe("#f59e0b");
		expect(root?.style.getPropertyValue("--tenant-on-accent")).toBe(nearBlack);
		// As text on the light theme's white, the accent is too light: it's darkened.
		expect(root?.style.getPropertyValue("--tenant-text-light")).not.toBe(
			"#f59e0b",
		);
	});

	it("keeps the theme's own colors for an accent it can't read", async () => {
		serve({ tenant: { displayName: "Unibank", accentColor: "blue" } });
		renderApp("/dashboard");
		await shell();

		expect(themed()).toBeNull();
	});

	it("isn't on the landing page, where nobody is signed in", async () => {
		stubFetch(() => problem(401, "http.unauthorized"));
		renderApp("/");

		await screen.findByRole("link", { name: fr.login_submit });
		expect(themed()).toBeNull();
	});
});

describe("the product tour", () => {
	// A modal dialog, named by its step's title.
	const tourTitle = () =>
		screen.queryByRole("dialog", { name: fr.tour_dashboard_title });

	it("opens on the first visit, and is saved once skipped", async () => {
		const saved = serve({ tourCompleted: false });
		renderApp("/dashboard");
		await shell();
		expect(tourTitle()).not.toBeNull();

		fireEvent.click(screen.getByRole("button", { name: fr.tour_skip }));

		expect(tourTitle()).toBeNull();
		await waitFor(() => expect(saved).toEqual([{ tourCompleted: true }]));
	});

	it("visits each page of the nav, each step its own, and is saved once finished", async () => {
		const errors = vi.spyOn(console, "error");
		const saved = serve({ tourCompleted: false });
		renderApp("/dashboard");
		await shell();
		const next = () =>
			fireEvent.click(screen.getByRole("button", { name: fr.tour_next }));

		next();
		await screen.findByText(fr.tour_audit_title);
		await waitFor(() => expect(currentUrl()).toBe("/audit"));
		next();
		await screen.findByText(fr.tour_settings_title);
		await waitFor(() => expect(currentUrl()).toBe("/settings"));
		next();
		await screen.findByText(fr.tour_ready_title);
		await waitFor(() => expect(currentUrl()).toBe("/dashboard"));
		fireEvent.click(screen.getByRole("button", { name: fr.tour_finish }));

		await waitFor(() => expect(saved).toEqual([{ tourCompleted: true }]));
		const keyWarnings = errors.mock.calls.filter((call) =>
			String(call[0]).includes("same key"),
		);
		expect(keyWarnings).toEqual([]);
		errors.mockRestore();
	});

	it("doesn't open once completed, and taking it again saves nothing", async () => {
		const saved = serve({ tourCompleted: true });
		renderApp("/dashboard");
		await shell();
		expect(tourTitle()).toBeNull();

		fireEvent.click(screen.getByRole("button", { name: fr.tour_start }));
		expect(tourTitle()).not.toBeNull();
		fireEvent.click(screen.getByRole("button", { name: fr.tour_skip }));

		expect(tourTitle()).toBeNull();
		// Nothing more to save: a PATCH would have been sent by now.
		await new Promise((resolve) => setTimeout(resolve, 50));
		expect(saved).toEqual([]);
	});

	itFollowsTheKeyboard(async () => {
		serve();
		renderApp("/dashboard");
		await shell();
		return screen.getByRole("button", { name: fr.tour_start });
	});

	const button = (name: string) =>
		screen.getByRole<HTMLButtonElement>("button", { name });

	it("starts on Next, and keeps the focus there to the last step", async () => {
		serve({ tourCompleted: false });
		renderApp("/dashboard");
		await shell();

		for (const next of [fr.tour_next, fr.tour_next, fr.tour_next]) {
			expect(document.activeElement).toBe(button(next));
			fireEvent.click(button(next));
		}
		expect(document.activeElement).toBe(button(fr.tour_finish));
	});

	it("keeps the focus when it's back at the first step, whose Previous is disabled", async () => {
		serve({ tourCompleted: false });
		renderApp("/dashboard");
		await shell();
		fireEvent.click(button(fr.tour_next));

		button(fr.tour_prev).focus();
		fireEvent.click(button(fr.tour_prev));

		expect(button(fr.tour_prev).disabled).toBe(true);
		expect(document.activeElement).toBe(button(fr.tour_next));
	});

	it("tells a screen reader each step: its text on opening, then its changes", async () => {
		serve({ tourCompleted: false });
		renderApp("/dashboard");
		await shell();
		const dialog = screen.getByRole("dialog", {
			name: fr.tour_dashboard_title,
			description: fr.tour_dashboard_desc,
		});
		const live = dialog.querySelector("[aria-live=polite]");

		fireEvent.click(button(fr.tour_next));

		expect(live?.isConnected).toBe(true);
		expect(live?.textContent).toBe(
			fr.tour_progress.replace("{step}", "2").replace("{total}", "4") +
				fr.tour_audit_title +
				fr.tour_audit_desc,
		);
	});

	it("is skipped by Escape, and saved", async () => {
		const saved = serve({ tourCompleted: false });
		renderApp("/dashboard");
		await shell();
		fireEvent.click(button(fr.tour_next));
		await waitFor(() => expect(currentUrl()).toBe("/audit"));

		fireEvent.keyDown(button(fr.tour_next), { key: "Escape" });

		expect(screen.queryByRole("dialog")).toBeNull();
		await waitFor(() => expect(saved).toEqual([{ tourCompleted: true }]));
		await waitFor(() => expect(currentUrl()).toBe("/dashboard"));
	});

	it("stays when the click is outside", async () => {
		const saved = serve({ tourCompleted: false });
		renderApp("/dashboard");
		await shell();

		const backdrop = screen.getByRole("dialog").previousElementSibling;
		fireEvent.click(backdrop as Element);

		expect(tourTitle()).not.toBeNull();
		expect(saved).toEqual([]);
	});
});

describe("the theme", () => {
	const toggle = (name = fr.theme_switchToDark) =>
		screen.getByRole<HTMLButtonElement>("button", { name });

	it("is saved when the user picks it, then shows", async () => {
		let answer: (response: Response) => void = () => {};
		const saved = serve(
			{},
			() => new Promise<Response>((resolve) => (answer = resolve)),
		);
		renderApp("/dashboard");
		await shell();

		fireEvent.click(toggle());

		await waitFor(() => expect(saved).toEqual([{ theme: "dark" }]));
		expect(toggle().disabled).toBe(true);
		expect(isDark()).toBe(false);

		answer(new Response(null, { status: 204 }));

		await waitFor(() => expect(isDark()).toBe(true));
		expect(localStorage.getItem("sgc.theme")).toBe("dark");
		expect(toggle(fr.theme_switchToLight).disabled).toBe(false);
	});

	it("stays as it was when saving fails, and says why", async () => {
		serve({}, () => {
			throw new TypeError("Failed to fetch");
		});
		// In English, where a message left in French would show.
		renderApp("/en/dashboard");
		await shell();

		fireEvent.click(toggle(en.theme_switchToDark));

		const status = await screen.findByText(
			`${en.prefs_notSaved} ${en.err_network_unreachable}`,
		);
		expect(isDark()).toBe(false);
		expect(toggle(en.theme_switchToDark).disabled).toBe(false);

		fireEvent.click(screen.getByRole("button", { name: en.c_close }));
		await waitFor(() => expect(status.isConnected).toBe(false));
	});

	it.each([
		["dark", "light"],
		["light", "dark"],
	] as const)("is the one the user saved (%s), whatever this browser had (%s)", async (theme, browser) => {
		localStorage.setItem("sgc.theme", browser);
		document.documentElement.classList.toggle("dark", browser === "dark");
		serve({ theme });
		renderApp("/dashboard");
		await shell();

		await waitFor(() => expect(isDark()).toBe(theme === "dark"));
		expect(localStorage.getItem("sgc.theme")).toBe(theme);
	});

	it("applies at once on the landing page, where nobody is signed in to save it", async () => {
		const sent = stubFetch(() => problem(401, "http.unauthorized"));
		renderApp("/");
		fireEvent.click(
			await screen.findByRole("button", { name: fr.theme_switchToDark }),
		);

		expect(isDark()).toBe(true);
		expect(localStorage.getItem("sgc.theme")).toBe("dark");
		expect(sent.map((s) => s.method)).not.toContain("PATCH");
	});

	it("is this browser's until the user picks one", async () => {
		localStorage.setItem("sgc.theme", "dark");
		document.documentElement.classList.add("dark");
		serve({ theme: null });
		renderApp("/dashboard");
		await shell();

		expect(isDark()).toBe(true);
		expect(localStorage.getItem("sgc.theme")).toBe("dark");
	});
});

describe("the language", () => {
	const switcher = () =>
		screen.getByRole<HTMLButtonElement>("button", {
			name: fr.login_changeLanguage.replace("{lang}", "EN"),
		});

	it("is saved when the user picks it, then the page loads again in it", async () => {
		const saved = serve();
		renderApp("/dashboard?tab=2");
		await shell();

		fireEvent.click(switcher());

		await waitFor(() =>
			expect(assignLocation).toHaveBeenCalledWith(
				`${window.location.origin}/en/dashboard?tab=2`,
			),
		);
		expect(saved).toEqual([{ locale: "en" }]);
	});

	it("can't be picked again while it's being saved", async () => {
		serve({}, () => new Promise<Response>(() => {}));
		renderApp("/dashboard");
		await shell();

		fireEvent.click(switcher());

		await waitFor(() => expect(switcher().disabled).toBe(true));
	});

	it("stays as it was when saving fails, and says why", async () => {
		serve({}, () =>
			problem(400, "validation.failed", {
				errors: { locale: ["identity.preferences.locale_not_supported"] },
			}),
		);
		renderApp("/dashboard");
		await shell();

		fireEvent.click(switcher());

		await screen.findByText(`${fr.prefs_notSaved} ${fr.err_validation_failed}`);
		expect(assignLocation).not.toHaveBeenCalled();
		expect(switcher().disabled).toBe(false);
	});

	it("is the one the user saved: the page loads again in it, without showing the shell", async () => {
		serve({ locale: "ht" });
		renderApp("/dashboard?tab=2");

		await waitFor(() =>
			expect(assignLocation).toHaveBeenCalledWith(
				`${window.location.origin}/ht/dashboard?tab=2`,
			),
		);
		expect(screen.queryByRole("navigation")).toBeNull();
	});

	it.each([
		["the page is already in it", "en", "/en/dashboard"],
		["the user hasn't picked one", null, "/dashboard"],
		["it isn't one of the app's", "es", "/dashboard"],
	])("stays when %s", async (_, locale, path) => {
		serve({ locale });
		renderApp(path);
		await shell();

		expect(assignLocation).not.toHaveBeenCalled();
	});
});
