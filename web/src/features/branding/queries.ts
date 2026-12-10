import {
	queryOptions,
	useMutation,
	useQuery,
	useQueryClient,
} from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import { ApiError } from "#/api/errors";
import type { components } from "#/api/schema";
import { sessionKeys } from "#/features/session/queries";

export type Branding = components["schemas"]["BrandingResponse"];
export type UpdateBrandingRequest =
	components["schemas"]["UpdateBrandingRequest"];

export const brandingKeys = {
	all: ["branding"] as const,
};

/** The tenant's branding (`GET /api/v1/tenant/branding`), for the settings page (G5). */
export const brandingQuery = queryOptions({
	queryKey: brandingKeys.all,
	queryFn: ({ signal }) =>
		unwrap(api.GET("/api/v1/tenant/branding", { signal })),
});

export function useBranding() {
	return useQuery(brandingQuery);
}

/**
 * Saves the branding (`PUT /api/v1/tenant/branding`). On success it keeps the saved branding and reloads the user, whose `tenant` the shell
 * shows. When someone else saved first (409 `tenancy.branding.concurrent_change`), nothing was saved: it reloads the branding they saved.
 */
export function useUpdateBranding() {
	const queryClient = useQueryClient();
	return useMutation({
		mutationFn: (branding: UpdateBrandingRequest) =>
			unwrap(api.PUT("/api/v1/tenant/branding", { body: branding })),
		onSuccess: (branding) => {
			queryClient.setQueryData(brandingQuery.queryKey, branding);
			return queryClient.invalidateQueries({ queryKey: sessionKeys.user() });
		},
		onError: (error) => {
			if (
				error instanceof ApiError &&
				error.code === "tenancy.branding.concurrent_change"
			) {
				return queryClient.invalidateQueries({ queryKey: brandingKeys.all });
			}
		},
	});
}
