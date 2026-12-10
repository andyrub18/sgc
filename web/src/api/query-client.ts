import { QueryClient } from "@tanstack/react-query";
import { ApiError } from "./errors";

const maxRetries = 2;

/**
 * Whether to try a failed query again: only when the server couldn't be reached or failed (5xx).
 * A 4xx is the API's answer, and asking again gives the same one.
 */
export function shouldRetry(failureCount: number, error: unknown): boolean {
	return (
		failureCount < maxRetries &&
		error instanceof ApiError &&
		(error.status === 0 || error.status >= 500)
	);
}

export function createQueryClient(): QueryClient {
	return new QueryClient({
		defaultOptions: {
			queries: { retry: shouldRetry },
			// A change sent twice could apply twice.
			mutations: { retry: false },
		},
	});
}
