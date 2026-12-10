import { vi } from "vitest";

/** A JSON response, as the API sends one. */
export function json(
	status: number,
	body: unknown,
	contentType = "application/json",
): Response {
	return new Response(JSON.stringify(body), {
		status,
		headers: { "Content-Type": contentType },
	});
}

/** A problem response (RFC 9457) with its stable code. */
export function problem(
	status: number,
	code: string,
	extra: Record<string, unknown> = {},
): Response {
	return json(status, { status, code, ...extra }, "application/problem+json");
}

/** A request as a test reads it: method, path and query, and the request itself. */
export type SentRequest = { method: string; path: string; request: Request };

/**
 * Replaces the global fetch with one that answers each request with `respond`'s response, and returns the requests it got.
 * Undo it with `vi.unstubAllGlobals()`.
 */
export function stubFetch(
	respond: (sent: SentRequest) => Response | Promise<Response>,
): SentRequest[] {
	const sent: SentRequest[] = [];
	vi.stubGlobal(
		"fetch",
		vi.fn(async (request: Request) => {
			const url = new URL(request.url);
			const entry = {
				method: request.method,
				path: url.pathname + url.search,
				request,
			};
			sent.push(entry);
			return respond(entry);
		}),
	);
	return sent;
}

/** `response`, a little later: long enough for whatever doesn't wait for it to finish first. */
export function later(response: Response): Promise<Response> {
	return new Promise((resolve) => setTimeout(() => resolve(response), 10));
}
