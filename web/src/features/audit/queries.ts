import { queryOptions, useQuery } from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import type { components, operations } from "#/api/schema";

export type AuditEntryPage = components["schemas"]["AuditEntryPage"];
export type AuditEntry = components["schemas"]["AuditEntryResponse"];
export type AuditChain = components["schemas"]["AuditChainResponse"];

/**
 * A page of the audit log: `pageSize`, the opaque `cursor` of the previous page's `nextCursor`, and the filters (any of `action`,
 * from `from` included to `to` excluded, as ISO 8601 instants with an offset). The server pages and filters (F4).
 */
export type AuditEntriesParams = NonNullable<
	operations["ListAuditEntries"]["parameters"]["query"]
>;

/** How long a page of the audit log stays fresh, in milliseconds. */
export const auditPageStaleTime = 5_000;

/** The audit log page's size: the API's default. */
export const auditPageSize = 50;

/** The parameters of the audit log page's request for the page after `cursor`, or for the first page, among the entries that `filter` keeps. */
export function auditPageParams(
	filter: Pick<AuditEntriesParams, "action" | "from" | "to">,
	cursor?: string,
): AuditEntriesParams {
	return cursor === undefined
		? { pageSize: auditPageSize, ...filter }
		: { pageSize: auditPageSize, ...filter, cursor };
}

export const auditKeys = {
	all: ["audit"] as const,
	entries: (params: AuditEntriesParams) =>
		[...auditKeys.all, "entries", params] as const,
	verify: () => [...auditKeys.all, "verify"] as const,
};

/** A page of the audit log (`GET /api/v1/audit/entries`). */
export function auditEntriesQuery(params: AuditEntriesParams) {
	return queryOptions({
		queryKey: auditKeys.entries(params),
		queryFn: ({ signal }) =>
			unwrap(
				api.GET("/api/v1/audit/entries", { params: { query: params }, signal }),
			),
		// The route's loader fetches the first page before the page shows (or as the pointer rests on the link). Fresh for a few seconds,
		// it isn't fetched again as the page mounts; short, the log's newest entries show the next time the page opens.
		staleTime: auditPageStaleTime,
	});
}

export function useAuditEntries(params: AuditEntriesParams) {
	return useQuery(auditEntriesQuery(params));
}

/**
 * Checks the audit log's hash chain (`GET /api/v1/audit/verify`), when the user asks: it reads the whole log, so it never runs by itself.
 * Call `refetch()` to run it; `data` holds the last result.
 */
export function useVerifyChain() {
	return useQuery({
		queryKey: auditKeys.verify(),
		queryFn: ({ signal }) =>
			unwrap(api.GET("/api/v1/audit/verify", { signal })),
		enabled: false,
	});
}
