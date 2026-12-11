import { useSuspenseQuery } from "@tanstack/react-query";
import { type CurrentUser, currentUserQuery } from "./queries";

/**
 * The signed-in user, for the shell's pages: `_main`'s guard loaded them, and the shell shows no page without one.
 * Its own module: the landing page imports `queries.ts`, and this hook would bring TanStack Query's observer into its first load.
 */
export function useSignedInUser(): CurrentUser {
	const { data: user } = useSuspenseQuery(currentUserQuery);
	if (user === null) {
		throw new Error(
			"useSignedInUser is for the shell's pages, which show only to a signed-in user.",
		);
	}
	return user;
}
