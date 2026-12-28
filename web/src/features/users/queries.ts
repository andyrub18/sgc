import { infiniteQueryOptions, queryOptions } from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import type { components } from "#/api/schema";
import { type UsersShown, userFilters } from "./shown";

export type UserListItem = components["schemas"]["UserListItem"];
/** A user, with their last sign-in, their pending invitation and the positions they hold now. */
export type User = components["schemas"]["UserResponse"];
export type Invitation = components["schemas"]["PendingInvitation"];

export const userKeys = {
	all: ["users"] as const,
	lists: () => [...userKeys.all, "list"] as const,
	list: ({ search, show }: UsersShown) =>
		[...userKeys.lists(), { search, show }] as const,
	details: (id: string) => [...userKeys.all, "details", id] as const,
	lookup: (text: string) => [...userKeys.all, "lookup", text] as const,
};

/** How long a page that shows an invitation on its way waits before it asks again, in milliseconds. */
export const sendingInterval = 5_000;

const isSending = ({ invitation }: Pick<UserListItem, "invitation">) =>
	invitation?.state === "sending";

/**
 * The users, by name, 50 at a time (`GET /api/v1/users`). The server pages, searches and filters (D6). While the list shows an invitation
 * whose email is on its way, it's asked again until the email has left, or hasn't.
 */
export const usersQuery = (shown: UsersShown) =>
	infiniteQueryOptions({
		queryKey: userKeys.list(shown),
		queryFn: ({ pageParam, signal }) =>
			unwrap(
				api.GET("/api/v1/users", {
					params: {
						query: {
							...(shown.show && userFilters[shown.show]),
							search: shown.search,
							cursor: pageParam,
						},
					},
					signal,
				}),
			),
		initialPageParam: undefined as string | undefined,
		getNextPageParam: ({ nextCursor }) => nextCursor ?? undefined,
		staleTime: 10_000,
		refetchInterval: ({ state }) =>
			(state.data?.pages.some(({ items }) => items.some(isSending)) ?? false) &&
			sendingInterval,
	});

/** A user (`GET /api/v1/users/{id}`). While their invitation's email is on its way, it's asked again until the email has left, or hasn't. */
export const userQuery = (id: string) =>
	queryOptions({
		queryKey: userKeys.details(id),
		queryFn: ({ signal }) =>
			unwrap(
				api.GET("/api/v1/users/{id}", { params: { path: { id } }, signal }),
			),
		staleTime: 10_000,
		refetchInterval: ({ state }) =>
			state.data !== undefined && isSending(state.data) && sendingInterval,
	});

/** The lookup's shortest text, and the most users it gives (D6): when it gives that many, there may be others. */
export const lookupMinLength = 2;
export const lookupMaxUsers = 20;

/** The users whose name or address holds each word of `text` (`GET /api/v1/users/lookup`), never a deactivated one. Every user may ask. */
export const userLookupQuery = (text: string) =>
	queryOptions({
		queryKey: userKeys.lookup(text),
		queryFn: ({ signal }) =>
			unwrap(
				api.GET("/api/v1/users/lookup", {
					params: { query: { q: text } },
					signal,
				}),
			),
		staleTime: 10_000,
	});
