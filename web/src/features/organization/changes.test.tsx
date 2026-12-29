import { renderHook } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import { roleKeys } from "#/features/roles/queries";
import { json, stubFetch } from "#/test/fetch";
import { withQueryClient } from "#/test/query-client";
import { useArchivePosition } from "./changes";
import { organizationKeys } from "./queries";

afterEach(() => vi.unstubAllGlobals());

it("archiving a position makes stale the org chart, and who has each role: a role's page says which positions are archived", async () => {
	stubFetch(() => json(200, {}));
	const { queryClient, wrapper } = withQueryClient();
	const stale = [
		organizationKeys.units(),
		roleKeys.holdersOf("auditor", false),
	];
	for (const key of stale) queryClient.setQueryData(key, {});
	queryClient.setQueryData(roleKeys.details("auditor"), {});
	const { result } = renderHook(() => useArchivePosition("pv-dir"), {
		wrapper,
	});

	await result.current.mutateAsync(undefined);

	const isStale = (key: readonly unknown[]) =>
		queryClient.getQueryState(key)?.isInvalidated;
	expect(stale.map(isStale)).toEqual([true, true]);
	expect(isStale(roleKeys.details("auditor"))).toBe(false);
});
