import { renderHook, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "#/api/errors";
import { json, later, problem, stubFetch } from "#/test/fetch";
import { withQueryClient } from "#/test/query-client";
import {
	type CurrentUser,
	currentUserQuery,
	signOut,
	useCurrentUser,
	useUpdatePreferences,
} from "./queries";

const user: CurrentUser = {
	id: "0193b0c4-5f1e-7a00-8000-000000000001",
	displayName: "Marie Joseph",
	email: "marie@example.org",
	locale: null,
	theme: null,
	tourCompleted: false,
	tenant: { displayName: "Unibank", accentColor: "#1d4ed8" },
	permissions: ["identity.me.manage"],
};

afterEach(() => vi.unstubAllGlobals());

describe("useCurrentUser", () => {
	it("gives the signed-in user", async () => {
		const sent = stubFetch(() => json(200, user));
		const { wrapper } = withQueryClient();

		const { result } = renderHook(() => useCurrentUser(), { wrapper });

		await waitFor(() => expect(result.current.isSuccess).toBe(true));
		expect(result.current.data).toEqual(user);
		expect(sent.map((s) => `${s.method} ${s.path}`)).toEqual(["GET /bff/user"]);
	});

	it.each([
		["without a session", () => problem(401, "http.unauthorized")],
		[
			"when the user no longer exists",
			() => problem(404, "identity.user.not_found"),
		],
	])("gives null %s", async (_, respond) => {
		stubFetch(respond);
		const { wrapper } = withQueryClient();

		const { result } = renderHook(() => useCurrentUser(), { wrapper });

		await waitFor(() => expect(result.current.isSuccess).toBe(true));
		expect(result.current.data).toBeNull();
	});

	it.each([
		[404, "tenancy.tenant.not_found"],
		[403, "authorization.permission_missing"],
	])("fails on any other error (%i %s)", async (status, code) => {
		stubFetch(() => problem(status, code));
		const { wrapper } = withQueryClient();

		const { result } = renderHook(() => useCurrentUser(), { wrapper });

		await waitFor(() => expect(result.current.isError).toBe(true));
		expect(result.current.error).toBeInstanceOf(ApiError);
		expect(result.current.error).toMatchObject({ status, code });
	});
	it("aborts its request when the query is cancelled", async () => {
		const sent = stubFetch(() => new Promise<Response>(() => {}));
		const { queryClient } = withQueryClient();

		const fetching = queryClient.fetchQuery(currentUserQuery);
		await waitFor(() => expect(sent).toHaveLength(1));
		await queryClient.cancelQueries({ queryKey: currentUserQuery.queryKey });

		expect(sent[0].request.signal.aborted).toBe(true);
		await expect(fetching).rejects.toThrow();
	});
});

describe("signOut", () => {
	it("ends the session, then goes where the server says", async () => {
		const sent = stubFetch(() =>
			json(200, { redirectUrl: "https://id.example.org/logout?x=1" }),
		);
		const navigate = vi.fn<(url: string) => void>();

		await signOut(navigate);

		expect(sent.map((s) => `${s.method} ${s.path}`)).toEqual([
			"POST /bff/logout",
		]);
		expect(sent[0].request.headers.get("X-CSRF")).toBe("1");
		expect(navigate).toHaveBeenCalledWith("https://id.example.org/logout?x=1");
	});

	it("stays on the page when signing out fails", async () => {
		stubFetch(() => problem(403, "csrf.header_missing"));
		const navigate = vi.fn<(url: string) => void>();

		await expect(signOut(navigate)).rejects.toMatchObject({
			code: "csrf.header_missing",
		});
		expect(navigate).not.toHaveBeenCalled();
	});
});

describe("useUpdatePreferences", () => {
	it("saves the preferences, then reloads the user", async () => {
		let saved = user;
		const sent = stubFetch(async ({ method, request }) => {
			if (method === "PATCH") {
				saved = { ...user, ...(await request.json()) };
				return new Response(null, { status: 204 });
			}
			return later(json(200, saved));
		});
		const { queryClient, wrapper } = withQueryClient();
		const { result } = renderHook(
			() => ({ user: useCurrentUser(), update: useUpdatePreferences() }),
			{ wrapper },
		);
		await waitFor(() => expect(result.current.user.isSuccess).toBe(true));

		await result.current.update.mutateAsync({ locale: "ht", theme: "dark" });

		// Saving ends once the user is reloaded, so the page never shows the old preferences as saved.
		expect(queryClient.getQueryData(currentUserQuery.queryKey)).toMatchObject({
			locale: "ht",
			theme: "dark",
		});
		expect(sent.map((s) => `${s.method} ${s.path}`)).toEqual([
			"GET /bff/user",
			"PATCH /api/v1/me/preferences",
			"GET /bff/user",
		]);
	});

	it("keeps what was saved when reloading the user fails", async () => {
		let saved = false;
		stubFetch(({ method }) => {
			if (method === "PATCH") {
				saved = true;
				return new Response(null, { status: 204 });
			}
			return saved
				? problem(400, "http.bad_request")
				: json(200, { ...user, locale: "ht" });
		});
		const { queryClient, wrapper } = withQueryClient();
		const { result } = renderHook(
			() => ({ user: useCurrentUser(), update: useUpdatePreferences() }),
			{ wrapper },
		);
		await waitFor(() => expect(result.current.user.isSuccess).toBe(true));

		await result.current.update.mutateAsync({ theme: "dark", locale: null });

		// A preference left out, or null, keeps its value.
		expect(queryClient.getQueryData(currentUserQuery.queryKey)).toEqual({
			...user,
			locale: "ht",
			theme: "dark",
		});
	});

	it("keeps the user when saving fails", async () => {
		const sent = stubFetch(({ method }) =>
			method === "PATCH"
				? problem(400, "validation.failed", {
						errors: { locale: ["identity.preferences.locale_not_supported"] },
					})
				: json(200, user),
		);
		const { wrapper } = withQueryClient();
		const { result } = renderHook(
			() => ({ user: useCurrentUser(), update: useUpdatePreferences() }),
			{ wrapper },
		);
		await waitFor(() => expect(result.current.user.isSuccess).toBe(true));

		await expect(
			result.current.update.mutateAsync({ locale: "es" }),
		).rejects.toMatchObject({
			fieldErrors: { locale: "identity.preferences.locale_not_supported" },
		});

		expect(sent.filter((s) => s.method === "GET")).toHaveLength(1);
	});
});
