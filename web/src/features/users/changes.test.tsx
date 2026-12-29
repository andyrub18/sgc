import { renderHook, waitFor } from "@testing-library/react";
import { afterEach, expect, it, vi } from "vitest";
import { organizationKeys } from "#/features/organization/queries";
import { roleKeys } from "#/features/roles/queries";
import { json, problem, stubFetch } from "#/test/fetch";
import { withQueryClient } from "#/test/query-client";
import {
	useDeactivateUser,
	useInviteUser,
	useReactivateUser,
	useResendInvitation,
} from "./changes";
import { userKeys } from "./queries";

afterEach(() => vi.unstubAllGlobals());

const marie = {
	person: {
		email: "marie@example.org",
		firstName: "Marie",
		lastName: "Joseph",
		language: null,
	},
	positionId: null,
	invitedId: null,
};
const invite = () => {
	const change = useInviteUser();
	return () => change.mutateAsync(marie);
};
const deactivate = () => {
	const change = useDeactivateUser("marie");
	return () => change.mutateAsync(undefined);
};
const reactivate = () => {
	const change = useReactivateUser("marie");
	return () => change.mutateAsync(undefined);
};
const resend = () => {
	const change = useResendInvitation("marie");
	return () => change.mutateAsync(undefined);
};

// The pages that the user comes back to: the lists, the user's page, the org chart, which shows who holds a position and who is deactivated,
// and a role's page, which shows who is deactivated too.
const users = [
	userKeys.list({ search: undefined, show: undefined }),
	userKeys.details("marie"),
];
const orgChart = [...organizationKeys.all, "anything"];
const roleHolders = roleKeys.holdersOf("auditor", false);

type Change = () => () => Promise<unknown>;

it.each<
	[string, Change, stale: (readonly unknown[])[], fresh: (readonly unknown[])[]]
>([
	["an invitation", invite, [...users, orgChart], [roleHolders]],
	["a deactivation", deactivate, [...users, orgChart, roleHolders], []],
	["a reactivation", reactivate, [...users, orgChart, roleHolders], []],
	["an invitation sent again", resend, users, [orgChart, roleHolders]],
])("%s makes stale what shows it, refused or not", async (_, use, stale, fresh) => {
	for (const answer of [
		() => json(201, { id: "marie" }),
		() => problem(409, "identity.user.already_deactivated"),
	]) {
		stubFetch(answer);
		const { queryClient, wrapper } = withQueryClient();
		for (const key of [...stale, ...fresh]) queryClient.setQueryData(key, {});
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
