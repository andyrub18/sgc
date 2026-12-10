/** The client's code for a call that never got an answer: the server couldn't be reached. */
export const networkErrorCode = "network.unreachable";

/** The code of an error response without a problem body, such as a proxy's HTML page. The API uses it too, for a status without a name. */
const unknownErrorCode = "http.error";

/**
 * A call that didn't succeed. `code` is the problem's stable code (C4), and `fieldErrors` holds, for a `validation.failed` problem,
 * one code per invalid field, by its camelCase path. The UI shows the message `messages/*.json` keeps for a code (`error-messages.ts`),
 * never `detail`, which is English text for developers.
 */
export class ApiError extends Error {
	readonly status: number;
	readonly code: string;
	readonly fieldErrors: Readonly<Record<string, string>>;
	/** The problem's `detail`: English, for developers and logs. */
	readonly detail: string | undefined;

	constructor(
		status: number,
		code: string,
		fieldErrors: Record<string, string> = {},
		detail?: string,
	) {
		super(detail ?? code);
		this.name = "ApiError";
		this.status = status;
		this.code = code;
		this.fieldErrors = fieldErrors;
		this.detail = detail;
	}
}

type Problem = { code: string; detail?: unknown; errors?: unknown };

function isProblem(body: unknown): body is Problem {
	return (
		typeof body === "object" &&
		body !== null &&
		typeof (body as { code?: unknown }).code === "string"
	);
}

// The API sends `{ "field": ["code"] }`, ASP.NET Core's shape, always with one code per field.
function fieldErrorsOf(problem: Problem): Record<string, string> {
	const fieldErrors: Record<string, string> = {};
	const errors = problem.errors;
	if (typeof errors !== "object" || errors === null) {
		return fieldErrors;
	}
	for (const [field, codes] of Object.entries(errors)) {
		if (Array.isArray(codes) && typeof codes[0] === "string") {
			fieldErrors[field] = codes[0];
		}
	}
	return fieldErrors;
}

/** The error for a response that isn't a success, from its problem body when it has one (RFC 9457). */
export function toApiError(status: number, body: unknown): ApiError {
	if (!isProblem(body)) return new ApiError(status, unknownErrorCode);
	const detail = typeof body.detail === "string" ? body.detail : undefined;
	return new ApiError(status, body.code, fieldErrorsOf(body), detail);
}
