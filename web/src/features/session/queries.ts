import {
	queryOptions,
	useMutation,
	useQuery,
	useQueryClient,
} from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import { ApiError } from "#/api/errors";
import type { components } from "#/api/schema";
import { assignLocation } from "#/lib/navigate";

export type CurrentUser = components["schemas"]["CurrentUserResponse"];
export type UpdatePreferencesRequest =
	components["schemas"]["UpdatePreferencesRequest"];

export const sessionKeys = {
	all: ["session"] as const,
	user: () => [...sessionKeys.all, "user"] as const,
};

/**
 * The signed-in user (`GET /bff/user`), or `null` when nobody is: no session (401), or a session whose user no longer exists
 * in this tenant (404 `identity.user.not_found`). The shell's guard reads it (G4). Since Phase 1's C7, the API refuses such a session
 * with 403 before it can answer 404, until D5 ends it with a 401.
 */
export const currentUserQuery = queryOptions({
	queryKey: sessionKeys.user(),
	// Fresh for a minute: the guard loads it, then the shell's components read it without asking again. After that, it's
	// asked again when the window regains focus, which notices a session that ended. Saving preferences or branding reloads it.
	staleTime: 60_000,
	queryFn: async ({ signal }): Promise<CurrentUser | null> => {
		try {
			return await unwrap(api.GET("/bff/user", { signal }));
		} catch (error) {
			if (
				error instanceof ApiError &&
				(error.status === 401 || error.code === "identity.user.not_found")
			) {
				return null;
			}
			throw error;
		}
	},
});

export function useCurrentUser() {
	return useQuery(currentUserQuery);
}

/**
 * Ends the session (`POST /bff/logout`), then goes to the URL it returns, which ends the identity provider's session and comes back to `/`.
 * A full-page navigation, so nothing of the session stays in memory.
 */
export async function signOut(
	navigate: (url: string) => void = assignLocation,
): Promise<void> {
	const { redirectUrl } = await unwrap(api.POST("/bff/logout"));
	navigate(redirectUrl);
}

export function useSignOut() {
	return useMutation({ mutationFn: () => signOut() });
}

/**
 * Saves the user's language, theme or tour state (`PATCH /api/v1/me/preferences`), then reloads the user, who carries them.
 * The user keeps what was saved even if reloading fails, so the shell never shows the choice from before.
 */
export function useUpdatePreferences() {
	const queryClient = useQueryClient();
	return useMutation({
		mutationFn: (preferences: UpdatePreferencesRequest) =>
			unwrap(api.PATCH("/api/v1/me/preferences", { body: preferences })),
		onSuccess: (_, preferences) => {
			// A preference left out, or null, keeps its value (D3).
			queryClient.setQueryData<CurrentUser | null>(
				sessionKeys.user(),
				(user) =>
					user && {
						...user,
						locale: preferences.locale ?? user.locale,
						theme: preferences.theme ?? user.theme,
						tourCompleted: preferences.tourCompleted ?? user.tourCompleted,
					},
			);
			return queryClient.invalidateQueries({ queryKey: sessionKeys.user() });
		},
	});
}
