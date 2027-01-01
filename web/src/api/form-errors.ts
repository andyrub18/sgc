import { ApiError } from "./errors";

/** The code of a form field's first error: a schema's issue, whose message is one of the API's codes, or a code the API answered with. */
export function firstCode(errors: readonly unknown[]): string | undefined {
	const [error] = errors;
	if (typeof error === "string") return error;
	if (typeof error === "object" && error !== null && "message" in error) {
		return String(error.message);
	}
	return undefined;
}

/**
 * What a form's `onSubmitAsync` returns for a refused save: a code per field, to show next to it until it changes. The API names the fields
 * of a `validation.failed`. `fieldOf` names the one that another refusal is about, such as a code already taken.
 */
export function fieldErrors(
	error: unknown,
	fieldOf: Readonly<Record<string, string>> = {},
): { fields: Record<string, string> } | undefined {
	if (!(error instanceof ApiError)) return undefined;
	const field = fieldOf[error.code];
	const fields =
		field === undefined ? { ...error.fieldErrors } : { [field]: error.code };
	return Object.keys(fields).length > 0 ? { fields } : undefined;
}

/**
 * The same, for a form that doesn't show every field that the API may name: `undefined` when one of them isn't in `shown`, since the user
 * would read nothing. The form then says why under its fields.
 */
export function shownFieldErrors(
	error: unknown,
	fieldOf: Readonly<Record<string, string>>,
	shown: readonly string[],
): { fields: Record<string, string> } | undefined {
	const refused = fieldErrors(error, fieldOf);
	return refused &&
		Object.keys(refused.fields).every((name) => shown.includes(name))
		? refused
		: undefined;
}
