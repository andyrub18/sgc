import { afterEach, describe, expect, it, vi } from "vitest";
import { assignLocation } from "#/lib/navigate";
import { json, problem } from "#/test/fetch";
import { createApiClient, signInUrl, unwrap } from "./client";
import { ApiError } from "./errors";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

function clientAnswering(respond: (request: Request) => Response) {
	const requests: Request[] = [];
	const navigate = vi.fn<(url: string) => void>();
	const client = createApiClient({
		fetch: async (request) => {
			requests.push(request);
			return respond(request);
		},
		navigate,
	});
	return { client, requests, navigate };
}

const branding = { displayName: "Unibank", accentColor: "#1d4ed8" };

describe("createApiClient", () => {
	afterEach(() => window.history.replaceState(null, "", "/"));

	it("sends X-CSRF and the session cookie to the same origin", async () => {
		const { client, requests } = clientAnswering(() => json(200, branding));

		await client.GET("/api/v1/tenant/branding");

		const [request] = requests;
		expect(request.url).toBe(
			`${window.location.origin}/api/v1/tenant/branding`,
		);
		expect(request.headers.get("X-CSRF")).toBe("1");
		expect(request.credentials).toBe("same-origin");
	});

	it("sends X-CSRF with a change too", async () => {
		const { client, requests } = clientAnswering(() => json(200, branding));

		await client.PUT("/api/v1/tenant/branding", { body: branding });

		expect(requests[0].method).toBe("PUT");
		expect(requests[0].headers.get("X-CSRF")).toBe("1");
		expect(await requests[0].json()).toEqual(branding);
	});

	it("signs in again on a 401, once, and comes back to the current page", async () => {
		window.history.replaceState(null, "", "/en/audit?action=a b");
		const { client, navigate } = clientAnswering(() =>
			problem(401, "http.unauthorized"),
		);

		await Promise.all([
			client.GET("/api/v1/tenant/branding"),
			client.GET("/api/v1/audit/verify"),
		]);

		expect(navigate).toHaveBeenCalledTimes(1);
		expect(navigate).toHaveBeenCalledWith(
			"/bff/login?returnUrl=%2Fen%2Faudit%3Faction%3Da%2520b",
		);
	});

	it("signs in again with a full-page navigation by default", async () => {
		const client = createApiClient({
			fetch: async () => problem(401, "http.unauthorized"),
		});

		await client.GET("/api/v1/tenant/branding");

		expect(assignLocation).toHaveBeenCalledWith("/bff/login?returnUrl=%2F");
	});

	it("reads a 401 on /bff/user as signed out, without signing in", async () => {
		const { client, navigate } = clientAnswering(() =>
			problem(401, "http.unauthorized"),
		);

		const { response } = await client.GET("/bff/user");

		expect(response.status).toBe(401);
		expect(navigate).not.toHaveBeenCalled();
	});

	it("doesn't sign in again on a 403", async () => {
		const { client, navigate } = clientAnswering(() =>
			problem(403, "authorization.permission_missing"),
		);

		await client.GET("/api/v1/audit/verify");

		expect(navigate).not.toHaveBeenCalled();
	});
});

describe("signInUrl", () => {
	afterEach(() => window.history.replaceState(null, "", "/"));

	it("returns to the current path and query by default", () => {
		window.history.replaceState(null, "", "/ht/dashboard?tab=2");

		expect(signInUrl()).toBe(
			"/bff/login?returnUrl=%2Fht%2Fdashboard%3Ftab%3D2",
		);
	});

	it("returns to the given path", () => {
		expect(signInUrl("/en/")).toBe("/bff/login?returnUrl=%2Fen%2F");
	});
});

describe("unwrap", () => {
	it("gives the data of a success", async () => {
		const { client } = clientAnswering(() => json(200, branding));

		await expect(
			unwrap(client.GET("/api/v1/tenant/branding")),
		).resolves.toEqual(branding);
	});

	it("gives undefined for a response without content", async () => {
		const { client } = clientAnswering(
			() => new Response(null, { status: 204 }),
		);

		await expect(
			unwrap(
				client.PATCH("/api/v1/me/preferences", { body: { theme: "dark" } }),
			),
		).resolves.toBeUndefined();
	});

	it("throws the problem of an error response", async () => {
		const { client } = clientAnswering(() =>
			problem(400, "validation.failed", {
				errors: { theme: ["identity.preferences.theme_not_supported"] },
			}),
		);

		const error = await unwrap(
			client.PATCH("/api/v1/me/preferences", { body: { theme: "pink" } }),
		).catch((thrown: unknown) => thrown);

		expect(error).toBeInstanceOf(ApiError);
		expect(error).toMatchObject({
			status: 400,
			code: "validation.failed",
			fieldErrors: { theme: "identity.preferences.theme_not_supported" },
		});
	});

	it("throws http.error for an error response that isn't a problem", async () => {
		const { client } = clientAnswering(
			() => new Response("<html>Bad gateway</html>", { status: 502 }),
		);

		await expect(
			unwrap(client.GET("/api/v1/tenant/branding")),
		).rejects.toMatchObject({ status: 502, code: "http.error" });
	});

	it("throws network.unreachable when no response arrives", async () => {
		const client = createApiClient({
			fetch: () => Promise.reject(new TypeError("Failed to fetch")),
		});

		await expect(unwrap(client.GET("/api/v1/tenant/branding"))).rejects.toEqual(
			new ApiError(0, "network.unreachable"),
		);
		await expect(
			unwrap(client.GET("/api/v1/tenant/branding")),
		).rejects.toMatchObject({ status: 0, code: "network.unreachable" });
	});

	it("lets a cancelled call reject as it did", async () => {
		const aborted = new DOMException(
			"The operation was aborted.",
			"AbortError",
		);
		const client = createApiClient({ fetch: () => Promise.reject(aborted) });

		await expect(unwrap(client.GET("/api/v1/tenant/branding"))).rejects.toBe(
			aborted,
		);
	});

	it("lets a success whose body isn't JSON reject as it did", async () => {
		const { client } = clientAnswering(
			() =>
				new Response("<!doctype html><html></html>", {
					status: 200,
					headers: { "Content-Type": "text/html", "Content-Length": "28" },
				}),
		);

		const error = await unwrap(client.GET("/api/v1/tenant/branding")).catch(
			(thrown: unknown) => thrown,
		);

		expect(error).toBeInstanceOf(SyntaxError);
		expect(error).not.toBeInstanceOf(ApiError);
	});
});
