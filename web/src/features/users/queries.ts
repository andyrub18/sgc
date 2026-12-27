import { queryOptions } from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";

export const userKeys = {
	all: ["users"] as const,
	lookup: (text: string) => [...userKeys.all, "lookup", text] as const,
};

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
