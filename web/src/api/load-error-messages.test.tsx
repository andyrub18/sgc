import { cleanup, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { json, problem, stubFetch } from "#/test/fetch";
import fr from "../../messages/fr.json";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const table = "#/api/server-error-messages";
const nameTaken = "access.role.name_taken";

// Each test starts as a page does, without the messages of the API's codes.
beforeEach(() => {
	vi.resetModules();
});

afterEach(() => {
	cleanup();
	vi.doUnmock(table);
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

const load = async () => ({
	...(await import("./load-error-messages")),
	...(await import("./error-messages")),
	...(await import("./client")),
});

describe("the messages of the API's codes", () => {
	it("aren't there with the page, unlike those of the codes it gives itself", async () => {
		const { messageForCode } = await load();

		expect(messageForCode(nameTaken)).toBe(fr.err_unknown);
		expect(messageForCode("network.unreachable")).toBe(
			fr.err_network_unreachable,
		);
		expect(messageForCode("validation.required")).toBe(
			fr.err_validation_required,
		);
	});

	it("are there when a call fails, before anyone shows its error", async () => {
		const { api, errorMessage, unwrap } = await load();
		stubFetch(() => problem(409, nameTaken));

		const shown = await unwrap(api.GET("/api/v1/tenant/branding")).catch(
			errorMessage,
		);

		expect(shown).toBe(fr.err_access_role_name_taken);
	});

	it("are there with an import's report, whose codes come in an answer that succeeded", async () => {
		const { messageForCode } = await load();
		const { checkFiles } = await import("#/features/import/queries");
		stubFetch(() =>
			json(200, {
				saved: false,
				units: null,
				positions: null,
				people: null,
				errors: [
					{ file: "units", line: null, column: null, code: "csv.empty" },
				],
			}),
		);

		const { report } = await checkFiles({ units: new File([], "u.csv") }, true);

		expect(report.errors.map(({ code }) => messageForCode(code))).toEqual([
			fr.err_csv_empty,
		]);
	});

	it("aren't loaded for a visitor who isn't signed in", async () => {
		const { api, loadedErrorMessages, unwrap } = await load();
		stubFetch(() => problem(401, "http.unauthorized"));

		await expect(unwrap(api.GET("/bff/user"))).rejects.toMatchObject({
			status: 401,
		});

		expect(loadedErrorMessages()).toBeUndefined();
	});

	it("leave an error its general message when they can't be loaded, and are asked for again", async () => {
		vi.doMock(table, () => {
			throw new Error("Failed to fetch dynamically imported module");
		});
		const { api, errorMessage, loadErrorMessages, messageForCode, unwrap } =
			await load();
		stubFetch(() => problem(409, nameTaken));

		const error = await unwrap(api.GET("/api/v1/tenant/branding")).catch(
			(e) => e,
		);
		expect(error).toMatchObject({ status: 409, code: nameTaken });
		expect(errorMessage(error)).toBe(fr.err_unknown);

		vi.doUnmock(table);
		await loadErrorMessages();
		expect(messageForCode(nameTaken)).toBe(fr.err_access_role_name_taken);
	});

	it("load once the shell shows, without waiting for an error", async () => {
		const { loadedErrorMessages } = await load();
		const { renderApp } = await import("#/test/app");
		stubFetch(() =>
			json(200, {
				id: "0193b0c4-5f1e-7a00-8000-000000000001",
				displayName: "Marie Joseph",
				email: null,
				locale: null,
				theme: null,
				tourCompleted: true,
				tenant: { displayName: "Unibank", accentColor: "#1d4ed8" },
				permissions: [],
			}),
		);
		renderApp("/dashboard");
		await screen.findByRole("navigation", {}, { timeout: 15_000 });

		await vi.waitFor(() => expect(loadedErrorMessages()).toBeDefined());
		// It compiles the whole app again, after the reset: seconds on a busy computer.
	}, 20_000);
});
