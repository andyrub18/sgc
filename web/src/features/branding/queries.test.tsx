import { renderHook, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { currentUserQuery, useCurrentUser } from "#/features/session/queries";
import {
	json,
	later,
	problem,
	type SentRequest,
	stubFetch,
} from "#/test/fetch";
import { withQueryClient } from "#/test/query-client";
import {
	type Branding,
	brandingQuery,
	useBranding,
	useUpdateBranding,
} from "./queries";

const stored: Branding = { displayName: "Unibank", accentColor: "#1d4ed8" };
const theirs: Branding = {
	displayName: "Unibank S.A.",
	accentColor: "#0f766e",
};
const mine: Branding = { displayName: "Unibank Haïti", accentColor: "#7c3aed" };

function user(tenant: Branding) {
	return {
		id: "0193b0c4-5f1e-7a00-8000-000000000001",
		displayName: "Marie Joseph",
		email: null,
		locale: null,
		theme: null,
		tourCompleted: true,
		tenant,
		permissions: [],
	};
}

// The branding page beside the shell, which shows the tenant from the user.
function renderBrandingPage() {
	const { queryClient, wrapper } = withQueryClient();
	const page = renderHook(
		() => ({
			branding: useBranding(),
			user: useCurrentUser(),
			update: useUpdateBranding(),
		}),
		{ wrapper },
	);
	return { ...page, queryClient };
}

const calls = (sent: SentRequest[]) => sent.map((s) => `${s.method} ${s.path}`);

afterEach(() => vi.unstubAllGlobals());

describe("useBranding", () => {
	it("gives the tenant's branding", async () => {
		const sent = stubFetch(() => json(200, stored));
		const { wrapper } = withQueryClient();

		const { result } = renderHook(() => useBranding(), { wrapper });

		await waitFor(() => expect(result.current.data).toEqual(stored));
		expect(calls(sent)).toEqual(["GET /api/v1/tenant/branding"]);
	});

	it("aborts its request when the query is cancelled", async () => {
		const sent = stubFetch(() => new Promise<Response>(() => {}));
		const { queryClient } = withQueryClient();

		const fetching = queryClient.fetchQuery(brandingQuery);
		await waitFor(() => expect(sent).toHaveLength(1));
		await queryClient.cancelQueries({ queryKey: brandingQuery.queryKey });

		expect(sent[0].request.signal.aborted).toBe(true);
		await expect(fetching).rejects.toThrow();
	});
});

describe("useUpdateBranding", () => {
	it("keeps the saved branding and reloads the user", async () => {
		let current = stored;
		const sent = stubFetch(async ({ method, path, request }) => {
			if (method === "PUT") {
				current = await request.json();
				return json(200, current);
			}
			return later(json(200, path === "/bff/user" ? user(current) : current));
		});
		const { result, queryClient } = renderBrandingPage();
		await waitFor(() => expect(result.current.user.isSuccess).toBe(true));
		await waitFor(() => expect(result.current.branding.isSuccess).toBe(true));

		await result.current.update.mutateAsync(mine);

		// Saving ends once the user is reloaded, so the shell never shows the old branding as saved.
		expect(queryClient.getQueryData(currentUserQuery.queryKey)?.tenant).toEqual(
			mine,
		);
		await waitFor(() => expect(result.current.branding.data).toEqual(mine));
		expect(calls(sent).slice(2)).toEqual([
			"PUT /api/v1/tenant/branding",
			"GET /bff/user",
		]);
	});

	it("reloads the branding someone else saved first, and keeps the user", async () => {
		let current = stored;
		const sent = stubFetch(({ method, path }) => {
			if (method === "PUT") {
				current = theirs;
				return problem(409, "tenancy.branding.concurrent_change");
			}
			return json(200, path === "/bff/user" ? user(stored) : current);
		});
		const { result } = renderBrandingPage();
		await waitFor(() => expect(result.current.user.isSuccess).toBe(true));
		await waitFor(() => expect(result.current.branding.isSuccess).toBe(true));

		await expect(result.current.update.mutateAsync(mine)).rejects.toMatchObject(
			{
				status: 409,
				code: "tenancy.branding.concurrent_change",
			},
		);

		await waitFor(() => expect(result.current.branding.data).toEqual(theirs));
		expect(calls(sent).slice(2)).toEqual([
			"PUT /api/v1/tenant/branding",
			"GET /api/v1/tenant/branding",
		]);
	});

	it("reloads nothing when the branding is refused", async () => {
		const sent = stubFetch(({ method, path }) => {
			if (method === "PUT") {
				return problem(400, "validation.failed", {
					errors: {
						accentColor: ["tenancy.branding.accent_color_low_contrast"],
					},
				});
			}
			return json(200, path === "/bff/user" ? user(stored) : stored);
		});
		const { result } = renderBrandingPage();
		await waitFor(() => expect(result.current.user.isSuccess).toBe(true));
		await waitFor(() => expect(result.current.branding.isSuccess).toBe(true));

		await expect(
			result.current.update.mutateAsync({ ...mine, accentColor: "#ffff00" }),
		).rejects.toMatchObject({
			fieldErrors: {
				accentColor: "tenancy.branding.accent_color_low_contrast",
			},
		});

		expect(calls(sent).slice(2)).toEqual(["PUT /api/v1/tenant/branding"]);
		expect(result.current.branding.data).toEqual(stored);
	});
});
