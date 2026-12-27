import createClient from "openapi-fetch";
import { assignLocation } from "#/lib/navigate";
import { ApiError, networkErrorCode, toApiError } from "./errors";
import { loadErrorMessages } from "./load-error-messages";
import type { paths } from "./schema";

type ApiClientOptions = {
	/** The browser's fetch by default. Tests pass their own. */
	fetch?: (request: Request) => Promise<Response>;
	/** A full-page navigation, to sign in again. `assignLocation` by default. */
	navigate?: (url: string) => void;
};

/** `GET /bff/login`, which comes back to `returnPath` after signing in: the current page by default, with its language prefix. */
export function signInUrl(
	returnPath = window.location.pathname + window.location.search,
): string {
	return `/bff/login?returnUrl=${encodeURIComponent(returnPath)}`;
}

// Its 401 means nobody is signed in: the session query reads it as "signed out" (features/session), and the shell's guard
// sends the visitor to the landing page.
const sessionPath = "/bff/user";

/** A client for the API (ADR-0012), typed from the OpenAPI document by `npm run api:gen`. */
export function createApiClient({
	fetch = (request) => globalThis.fetch(request),
	navigate = assignLocation,
}: ApiClientOptions = {}) {
	const client = createClient<paths>({
		baseUrl: window.location.origin,
		credentials: "same-origin",
		fetch,
	});

	let signingIn = false;
	client.use({
		onRequest({ request }) {
			// ADR-0006: every call carries it. openapi-typescript ignores the document's csrf security scheme, so nothing else adds it.
			request.headers.set("X-CSRF", "1");
			return request;
		},
		onResponse({ response, schemaPath }) {
			// The session ended (it expired, or the user signed out in another tab): sign in again and come back here.
			// Once, however many calls fail together.
			if (response.status === 401 && schemaPath !== sessionPath && !signingIn) {
				signingIn = true;
				navigate(signInUrl());
			}
			return undefined;
		},
	});

	return client;
}

/** The app's client. */
export const api = createApiClient();

type CallResult<T> = { data?: T; error?: unknown; response: Response };

/**
 * The call's data, or an `ApiError`: from the problem of an error response, or with the code `network.unreachable` when the server
 * couldn't be reached. Anything else rejects as it did: a call that TanStack Query cancelled, or a success whose body isn't JSON.
 * An endpoint without content (204) gives `undefined`.
 */
export async function unwrap<T>(
	call: Promise<CallResult<T>>,
): Promise<[T] extends [never] ? undefined : T> {
	let result: CallResult<T>;
	try {
		result = await call;
	} catch (error) {
		// What fetch rejects with when no response arrives: offline, DNS, refused connection, CORS.
		if (error instanceof TypeError) throw new ApiError(0, networkErrorCode);
		throw error;
	}
	if (!result.response.ok) {
		// The error can then be shown at once, with its own message. A 401 shows none: it leads to the sign-in.
		if (result.response.status !== 401) await loadErrorMessages();
		throw toApiError(result.response.status, result.error);
	}
	return result.data as [T] extends [never] ? undefined : T;
}
