import { m } from "#/paraglide/messages";
import { ApiError } from "./errors";
import { loadedErrorMessages } from "./load-error-messages";

/**
 * The codes the app gives itself, with no answer from the API: a server that can't be reached, the rules a form checks before
 * it sends anything (`features/<f>/schemas.ts`), and what a list's filter can't apply. Their messages load with the page.
 * All the others are in `server-error-messages.ts`, which loads when it's needed. A code in neither shows `err_unknown`.
 */
const clientErrorMessages = new Map<string, () => string>([
	["network.unreachable", m.err_network_unreachable],
	["period.reversed", m.err_period_reversed],
	["validation.required", m.err_validation_required],
	["validation.length", m.err_validation_length],
	["validation.range", m.err_validation_range],
	["validation.format", m.err_validation_format],
	[
		"tenancy.branding.accent_color_low_contrast",
		m.err_tenancy_branding_accent_color_low_contrast,
	],
]);

/** The codes whose message loads with the page. */
export const clientErrorCodes: readonly string[] = [
	...clientErrorMessages.keys(),
];

/** The message key of a code: `err_` and the code with its dots as underscores. */
export function messageKey(code: string): string {
	return `err_${code.replaceAll(".", "_")}`;
}

/** The message for a code, in the current language: its own, or a general one. */
export function messageForCode(code: string): string {
	const message =
		clientErrorMessages.get(code) ?? loadedErrorMessages()?.get(code);
	return (message ?? m.err_unknown)();
}

/** The message for whatever a call threw. */
export function errorMessage(error: unknown): string {
	return error instanceof ApiError
		? messageForCode(error.code)
		: m.err_unknown();
}
