import {
	cleanup,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "#/features/session/queries";
import { renderApp } from "#/test/app";
import { json, problem, stubFetch } from "#/test/fetch";
import en from "../../../messages/en.json";
import fr from "../../../messages/fr.json";
import type { Branding, UpdateBrandingRequest } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const admin: CurrentUser = {
	id: "0193b0c4-5f1e-7a00-8000-000000000001",
	displayName: "Marie Joseph",
	email: "marie@example.org",
	locale: null,
	theme: null,
	tourCompleted: true,
	tenant: { displayName: "Unibank", accentColor: "#1d4ed8" },
	permissions: [
		"identity.me.manage",
		"tenancy.branding.read",
		"tenancy.branding.manage",
		"audit.read",
		"audit.verify",
	],
};

const reader: CurrentUser = {
	...admin,
	displayName: "Paul Pierre",
	permissions: ["identity.me.manage", "tenancy.branding.read"],
};

/**
 * The BFF and the branding endpoints, for `user`. `stored` is the tenant's branding, which `/bff/user` carries too.
 * `save` answers the PUT: by default it stores the values, as the API does, and returns them.
 */
function serve(
	user: CurrentUser,
	save?: (body: UpdateBrandingRequest) => Response | Promise<Response>,
) {
	const state = { stored: { ...user.tenant } as Branding };
	const saved: UpdateBrandingRequest[] = [];
	const sent = stubFetch(async ({ method, path, request }) => {
		if (path === "/bff/user")
			return json(200, { ...user, tenant: state.stored });
		if (path === "/api/v1/tenant/branding" && method === "GET") {
			return json(200, state.stored);
		}
		if (path === "/api/v1/tenant/branding" && method === "PUT") {
			const body: UpdateBrandingRequest = await request.json();
			saved.push(body);
			if (save) return save(body);
			state.stored = {
				displayName: body.displayName.trim(),
				accentColor: body.accentColor.toLowerCase(),
			};
			return json(200, state.stored);
		}
		return problem(404, "http.not_found");
	});
	return { state, saved, sent };
}

// The first render compiles the route chunks, which can take longer than findBy's default second.
const nameField = () =>
	screen.findByLabelText<HTMLInputElement>(
		fr.settings_displayName,
		{},
		{ timeout: 5000 },
	);
const colorField = () =>
	screen.getByLabelText<HTMLInputElement>(fr.settings_accentColor);
const type = (input: HTMLInputElement, value: string) =>
	fireEvent.change(input, { target: { value } });
const saveButton = () => screen.queryByRole("button", { name: fr.c_save });

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("Settings → Branding", () => {
	it("shows the stored branding, saves a change, and the shell shows it", async () => {
		const { saved } = serve(admin);
		renderApp("/settings");

		const name = await nameField();
		expect(name.value).toBe("Unibank");
		expect(colorField().value).toBe("#1d4ed8");

		type(name, "  Unibank SA ");
		type(colorField(), "#0F766E");
		fireEvent.click(saveButton() as HTMLElement);

		await screen.findByText(fr.settings_saved);
		expect(saved).toEqual([
			{ displayName: "  Unibank SA ", accentColor: "#0F766E" },
		]);
		// The form starts again from what the API stored, and the SideBar shows the new name.
		await waitFor(() => expect(name.isConnected).toBe(false));
		expect((await nameField()).value).toBe("Unibank SA");
		expect(colorField().value).toBe("#0f766e");
		await screen.findByText("Unibank SA", { selector: "div" });
		// The shell takes the new accent at once (G7).
		expect(
			document
				.querySelector<HTMLElement>(".tenant-accent")
				?.style.getPropertyValue("--tenant-accent"),
		).toBe("#0f766e");
	});

	it("picks the color with the color input too", async () => {
		serve(admin);
		renderApp("/settings");
		await nameField();

		type(
			screen.getByLabelText<HTMLInputElement>(fr.settings_pickColor),
			"#0f766e",
		);

		expect(colorField().value).toBe("#0f766e");
	});

	it("checks the values as the API does, and sends nothing until they pass", async () => {
		const { saved } = serve(admin);
		renderApp("/settings");
		const name = await nameField();

		type(name, "U");
		type(colorField(), "#777777");
		await screen.findByText(fr.err_validation_length);
		screen.getByText(fr.err_tenancy_branding_accent_color_low_contrast);
		expect(name.getAttribute("aria-invalid")).toBe("true");
		fireEvent.click(saveButton() as HTMLElement);

		await new Promise((resolve) => setTimeout(resolve, 50));
		expect(saved).toEqual([]);

		type(name, "Unibank SA");
		type(colorField(), "blue");
		await waitFor(() =>
			expect(screen.queryByText(fr.err_validation_length)).toBeNull(),
		);
		screen.getByText(fr.err_validation_format);
		expect(name.getAttribute("aria-invalid")).toBe("false");
	});

	it("shows the API's codes next to their fields, until the field changes", async () => {
		serve(admin, () =>
			problem(400, "validation.failed", {
				errors: { displayName: ["validation.format"] },
			}),
		);
		renderApp("/settings");
		const name = await nameField();

		type(name, "Unibank SA");
		fireEvent.click(saveButton() as HTMLElement);

		await screen.findByText(fr.err_validation_format);
		screen.getByText(fr.err_validation_failed);
		expect(name.getAttribute("aria-describedby")).toContain(
			"branding-displayName-error",
		);

		type(name, "Unibank S.A.");
		await waitFor(() =>
			expect(screen.queryByText(fr.err_validation_format)).toBeNull(),
		);
	});

	it("says when someone else saved first, and shows what they saved", async () => {
		const { state } = serve(admin, () => {
			state.stored = { displayName: "Banque Une", accentColor: "#0f766e" };
			return problem(409, "tenancy.branding.concurrent_change");
		});
		renderApp("/settings");

		type(await nameField(), "Unibank SA");
		fireEvent.click(saveButton() as HTMLElement);

		await screen.findByText(fr.err_tenancy_branding_concurrent_change);
		await waitFor(async () =>
			expect((await nameField()).value).toBe("Banque Une"),
		);
		expect(colorField().value).toBe("#0f766e");
	});

	it("sends one save at a time", async () => {
		let answer: (response: Response) => void = () => {};
		const { sent } = serve(
			admin,
			() => new Promise<Response>((resolve) => (answer = resolve)),
		);
		const puts = () => sent.filter((request) => request.method === "PUT");
		renderApp("/settings");
		type(await nameField(), "Unibank SA");

		fireEvent.click(saveButton() as HTMLElement);
		const saving = await screen.findByRole<HTMLButtonElement>("button", {
			name: fr.c_saving,
		});

		expect(saving.disabled).toBe(true);
		fireEvent.click(saving);
		await new Promise((resolve) => setTimeout(resolve, 50));
		expect(puts()).toHaveLength(1);
		answer(json(200, { displayName: "Unibank SA", accentColor: "#1d4ed8" }));
		await screen.findByText(fr.settings_saved);
	});

	it("is read-only for a user who can't change it", async () => {
		serve(reader);
		renderApp("/settings");

		const name = await nameField();
		expect(name.value).toBe("Unibank");
		expect(name.readOnly).toBe(true);
		expect(colorField().readOnly).toBe(true);
		expect(
			screen.getByLabelText<HTMLInputElement>(fr.settings_pickColor).disabled,
		).toBe(true);
		expect(saveButton()).toBeNull();
		screen.getByText(fr.settings_readOnly);
	});

	it("is in the page's language, with one h1, the TopBar's", async () => {
		serve(admin);
		renderApp("/en/settings");

		await screen.findByLabelText(
			en.settings_displayName,
			{},
			{ timeout: 5000 },
		);
		const section = screen.getByRole("region", {
			name: en.settings_brandingTitle,
		});
		within(section).getByText(en.settings_brandingDesc);
		within(section).getByRole("button", { name: en.c_save });
		expect(
			screen.getAllByRole("heading", { level: 1 }).map((h) => h.textContent),
		).toEqual([en.nav_settings]);
	});

	it("says why the branding couldn't be loaded, and loads it again", async () => {
		let fail = true;
		stubFetch(({ path }) => {
			if (path === "/bff/user") return json(200, admin);
			if (fail) {
				fail = false;
				return problem(404, "tenancy.tenant.not_found");
			}
			return json(200, admin.tenant);
		});
		renderApp("/settings");

		const alert = await screen.findByRole("alert", {}, { timeout: 5000 });
		expect(alert.textContent).toContain(fr.page_errorTitle);
		expect(alert.textContent).toContain(fr.err_tenancy_tenant_not_found);
		fireEvent.click(within(alert).getByRole("button", { name: fr.c_retry }));

		expect((await nameField()).value).toBe("Unibank");
	});
});
