import { renderHook, waitFor } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import { organizationKeys } from "#/features/organization/queries";
import { sessionKeys } from "#/features/session/queries";
import { json, problem, stubFetch } from "#/test/fetch";
import { withQueryClient } from "#/test/query-client";
import {
	useAssignRole,
	useChangeAssignmentEnd,
	useChangeRole,
	useCreateRole,
	useDeleteRole,
	useRevokeAssignment,
} from "./changes";
import { roleKeys } from "./queries";

afterEach(() => vi.unstubAllGlobals());

const fields = { name: "Lecteur", description: "", permissions: [] };
const create = () => {
	const change = useCreateRole();
	return () => change.mutateAsync(fields);
};
const edit = () => {
	const change = useChangeRole({ id: "lecteur", version: "1" });
	return () => change.mutateAsync(fields);
};
const remove = () => {
	const change = useDeleteRole("lecteur");
	return () => change.mutateAsync(undefined);
};
const assign = () => {
	const change = useAssignRole();
	return () =>
		change.mutateAsync({
			roleId: "lecteur",
			principalType: "position",
			principalId: "pv-dir",
			unitId: null,
			includeSubUnits: false,
		});
};
const changeEnd = () => {
	const change = useChangeAssignmentEnd("a1");
	return () => change.mutateAsync(null);
};
const revoke = () => {
	const change = useRevokeAssignment("a1");
	return () => change.mutateAsync(undefined);
};

const list = roleKeys.list();
const page = roleKeys.details("lecteur");
// The user may hold the role: their menu, their buttons, and what they may do on each unit of the org chart.
const rights = [sessionKeys.user(), organizationKeys.units()];
// A role assignment shows on the page of the role, of the person and of the position.
const assignments = [
	roleKeys.holdersOf("lecteur", false),
	roleKeys.holdersOf("lecteur", true),
	roleKeys.of("user", "marie"),
	roleKeys.of("position", "pv-dir"),
];

type Change = () => () => Promise<unknown>;

it.each<
	[string, Change, stale: (readonly unknown[])[], fresh: (readonly unknown[])[]]
>([
	["a creation", create, [list], rights],
	["a change", edit, [list, page, ...rights], []],
	["a deletion", remove, [list], [page, ...rights]],
	["a new assignment", assign, [...assignments, ...rights], []],
	["another end", changeEnd, [...assignments, ...rights], []],
	["a revocation", revoke, [...assignments, ...rights], []],
])("%s makes stale what shows it, refused or not", async (_, use, stale, fresh) => {
	for (const answer of [
		() => json(200, { id: "lecteur" }),
		() => problem(409, "access.role.name_taken"),
	]) {
		stubFetch(answer);
		const { queryClient, wrapper } = withQueryClient();
		for (const key of [...stale, ...fresh]) queryClient.setQueryData(key, []);
		const { result } = renderHook(use, { wrapper });

		await result.current().catch(() => undefined);

		const isStale = (key: readonly unknown[]) =>
			queryClient.getQueryState(key)?.isInvalidated;
		await waitFor(() =>
			expect(stale.map(isStale)).toEqual(stale.map(() => true)),
		);
		expect(fresh.map(isStale)).toEqual(fresh.map(() => false));
	}
});
