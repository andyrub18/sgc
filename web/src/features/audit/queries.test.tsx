import { renderHook, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { json, stubFetch } from "#/test/fetch";
import { withQueryClient } from "#/test/query-client";
import {
	type AuditEntriesParams,
	auditEntriesQuery,
	auditKeys,
	useAuditEntries,
	useVerifyChain,
} from "./queries";

const emptyPage = { items: [], nextCursor: null };
const firstPage: AuditEntriesParams = { pageSize: 10 };

afterEach(() => vi.unstubAllGlobals());

describe("useAuditEntries", () => {
	it("sends the page and the filters as the query string", async () => {
		const sent = stubFetch(() => json(200, emptyPage));
		const { wrapper } = withQueryClient();

		const { result } = renderHook(
			() =>
				useAuditEntries({
					pageSize: 20,
					cursor: "41",
					action: ["tenancy.branding.changed", "identity.user.signed_in"],
					from: "2026-12-01T00:00:00-05:00",
					to: "2026-12-10T00:00:00-05:00",
				}),
			{ wrapper },
		);

		await waitFor(() => expect(result.current.data).toEqual(emptyPage));
		const url = new URL(sent[0].request.url);
		expect(url.pathname).toBe("/api/v1/audit/entries");
		expect(url.searchParams.get("pageSize")).toBe("20");
		expect(url.searchParams.get("cursor")).toBe("41");
		expect(url.searchParams.getAll("action")).toEqual([
			"tenancy.branding.changed",
			"identity.user.signed_in",
		]);
		expect(url.searchParams.get("from")).toBe("2026-12-01T00:00:00-05:00");
		expect(url.searchParams.get("to")).toBe("2026-12-10T00:00:00-05:00");
	});

	it("keeps each page and filter apart", async () => {
		const sent = stubFetch(({ path }) =>
			json(200, {
				items: [],
				nextCursor: path.includes("cursor") ? null : "7",
			}),
		);
		const { wrapper } = withQueryClient();
		const { result, rerender } = renderHook(
			(params: AuditEntriesParams) => useAuditEntries(params),
			{ wrapper, initialProps: firstPage },
		);
		await waitFor(() => expect(result.current.data?.nextCursor).toBe("7"));

		rerender({ pageSize: 10, cursor: "7" });

		await waitFor(() => expect(result.current.data?.nextCursor).toBeNull());
		expect(sent.map((s) => s.path)).toEqual([
			"/api/v1/audit/entries?pageSize=10",
			"/api/v1/audit/entries?pageSize=10&cursor=7",
		]);
		expect(auditKeys.entries({ pageSize: 10, cursor: "7" })).toEqual([
			"audit",
			"entries",
			{ pageSize: 10, cursor: "7" },
		]);
	});
});

describe("cancelling", () => {
	it("aborts the request for a page", async () => {
		const sent = stubFetch(() => new Promise<Response>(() => {}));
		const { queryClient } = withQueryClient();

		const fetching = queryClient.fetchQuery(auditEntriesQuery(firstPage));
		await waitFor(() => expect(sent).toHaveLength(1));
		await queryClient.cancelQueries({ queryKey: auditKeys.entries(firstPage) });

		expect(sent[0].request.signal.aborted).toBe(true);
		await expect(fetching).rejects.toThrow();
	});

	it("aborts the chain check", async () => {
		const sent = stubFetch(() => new Promise<Response>(() => {}));
		const { queryClient, wrapper } = withQueryClient();
		const { result } = renderHook(() => useVerifyChain(), { wrapper });

		const checking = result.current.refetch();
		await waitFor(() => expect(sent).toHaveLength(1));
		await queryClient.cancelQueries({ queryKey: auditKeys.verify() });

		expect(sent[0].request.signal.aborted).toBe(true);
		await checking;
	});
});

describe("useVerifyChain", () => {
	it("checks the chain only when asked", async () => {
		const chain = {
			intact: true,
			verifiedEntries: 3,
			head: null,
			brokenLink: null,
		};
		const sent = stubFetch(() => json(200, chain));
		const { wrapper } = withQueryClient();
		// As a component would, it reads data while rendering: TanStack Query re-renders only for what was read.
		const { result } = renderHook(
			() => {
				const { data, refetch } = useVerifyChain();
				return { data, refetch };
			},
			{ wrapper },
		);

		await new Promise((resolve) => setTimeout(resolve, 20));
		expect(sent).toHaveLength(0);

		await result.current.refetch();

		await waitFor(() => expect(result.current.data).toEqual(chain));
		expect(sent.map((s) => s.path)).toEqual(["/api/v1/audit/verify"]);
	});
});
