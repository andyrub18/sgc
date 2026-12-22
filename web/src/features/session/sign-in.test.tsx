import {
	act,
	cleanup,
	fireEvent,
	screen,
	waitFor,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { currentUrl, renderApp } from "#/test/app";
import { json, problem, stubFetch } from "#/test/fetch";
import en from "../../../messages/en.json";
import fr from "../../../messages/fr.json";
import { type CurrentUser, sessionKeys } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const user: CurrentUser = {
	id: "0193b0c4-5f1e-7a00-8000-000000000001",
	displayName: "Marie Joseph",
	email: null,
	locale: null,
	theme: null,
	tourCompleted: true,
	tenant: { displayName: "Unibank", accentColor: "#1d4ed8" },
	permissions: ["identity.me.manage"],
};

const signedIn = () => json(200, user);
const signedOut = () => problem(401, "http.unauthorized");

// The first render compiles the route chunks, which can take longer than findByRole's default second.
async function signInLink(name = fr.login_submit) {
	return (
		await screen.findByRole("link", { name }, { timeout: 5000 })
	).getAttribute("href");
}

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("the landing page", () => {
	it("offers to sign in, coming back to the dashboard in the page's language", async () => {
		stubFetch(signedOut);
		renderApp("/en/");

		expect(await signInLink(en.login_submit)).toBe(
			"/bff/login?returnUrl=%2Fen%2Fdashboard",
		);
	});

	it("comes back to the page the visitor asked for", async () => {
		stubFetch(signedOut);
		renderApp("/en/?redirect=%2Fdashboard%3Ftab%3D2");

		expect(await signInLink(en.login_submit)).toBe(
			`/bff/login?returnUrl=${encodeURIComponent("/en/dashboard?tab=2")}`,
		);
	});

	it.each([
		["//evil.example", "%2F%2Fevil.example"],
		["/\\evil.example", "%2F%5Cevil.example"],
		["https://evil.example", "https%3A%2F%2Fevil.example"],
	])("ignores a redirect to another site (%s)", async (_, redirect) => {
		stubFetch(signedOut);
		renderApp(`/?redirect=${redirect}`);

		expect(await signInLink()).toBe("/bff/login?returnUrl=%2Fdashboard");
	});

	it.each([
		["identity.user.deactivated", fr.err_identity_user_deactivated],
		["identity.user.not_invited", fr.err_identity_user_not_invited],
	])("shows why a sign-in was refused (%s)", async (code, message) => {
		stubFetch(signedOut);
		renderApp(`/?error=${code}`);

		expect((await screen.findByRole("alert")).textContent).toContain(message);
	});

	it("shows the general message for a code it doesn't know, never the parameter", async () => {
		stubFetch(signedOut);
		renderApp("/?error=Votre%20compte%20est%20bloqu%C3%A9");

		const alert = await screen.findByRole("alert");
		expect(alert.textContent).toContain(fr.err_unknown);
		expect(alert.textContent).not.toContain("bloqué");
	});

	it("shows no alert without an error", async () => {
		stubFetch(signedOut);
		renderApp("/");

		await signInLink();
		expect(screen.queryByRole("alert")).toBeNull();
	});

	it("sends a signed-in visitor on to the dashboard", async () => {
		stubFetch(signedIn);
		renderApp("/en/");

		await waitFor(() => expect(currentUrl()).toBe("/en/dashboard"));
	});

	it("sends a signed-in visitor on to the page asked for", async () => {
		stubFetch(signedIn);
		renderApp("/?redirect=%2Fdashboard%3Ftab%3D2");

		await waitFor(() => expect(currentUrl()).toBe("/dashboard?tab=2"));
	});

	it("still shows when the session can't be read", async () => {
		stubFetch(() => problem(404, "tenancy.tenant.not_found"));
		renderApp("/");

		expect(await signInLink()).toBe("/bff/login?returnUrl=%2Fdashboard");
	});
});

describe("the shell's guard", () => {
	it("sends an anonymous visitor to the landing page, which comes back after signing in", async () => {
		stubFetch(signedOut);
		renderApp("/en/dashboard?tab=2");

		await waitFor(() =>
			expect(currentUrl()).toBe(
				`/en/?redirect=${encodeURIComponent("/dashboard?tab=2")}`,
			),
		);
		expect(await signInLink(en.login_submit)).toBe(
			`/bff/login?returnUrl=${encodeURIComponent("/en/dashboard?tab=2")}`,
		);
	});

	it("shows the shell to a signed-in user", async () => {
		const sent = stubFetch(signedIn);
		renderApp("/dashboard");

		await screen.findByRole("button", { name: fr.nav_logout });
		expect(currentUrl()).toBe("/dashboard");
		expect(sent.map((s) => s.path)).toEqual(["/bff/user"]);
	});

	it("explains a session that can't be loaded, and tries again", async () => {
		let answer = () => problem(404, "tenancy.tenant.not_found");
		stubFetch(() => answer());
		renderApp("/dashboard");

		const alert = await screen.findByRole("alert");
		expect(alert.textContent).toContain(fr.session_error_title);
		expect(alert.textContent).toContain(fr.err_tenancy_tenant_not_found);

		answer = signedIn;
		fireEvent.click(screen.getByRole("button", { name: fr.c_retry }));

		await screen.findByRole("button", { name: fr.nav_logout });
	});

	it("goes back to the landing page when the session ends", async () => {
		let answer = signedIn;
		stubFetch(() => answer());
		const { queryClient } = renderApp("/dashboard");
		await screen.findByRole("button", { name: fr.nav_logout });

		answer = signedOut;
		await act(() =>
			queryClient.refetchQueries({ queryKey: sessionKeys.user() }),
		);

		await waitFor(() => expect(currentUrl()).toBe("/?redirect=%2Fdashboard"));
		expect(await signInLink()).toBe("/bff/login?returnUrl=%2Fdashboard");
	});
});
