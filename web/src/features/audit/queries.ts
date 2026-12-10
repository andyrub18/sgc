import { queryOptions, useQuery } from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import type { components, operations } from "#/api/schema";

export type AuditEntryPage = components["schemas"]["AuditEntryPage"];
export type AuditChain = components["schemas"]["AuditChainResponse"];

/**
 * A page of the audit log: `pageSize`, the opaque `cursor` of the previous page's `nextCursor`, and the filters (any of `action`,
 * from `from` included to `to` excluded, as ISO 8601 instants with an offset). The server pages and filters (F4).
 */
export type AuditEntriesParams = NonNullable<
	operations["ListAuditEntries"]["parameters"]["query"]
>;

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
