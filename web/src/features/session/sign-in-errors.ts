import { m } from "#/paraglide/messages";

// The codes a refused sign-in brings back to the landing page (`/?error=…`, D4). They have their own table because
// `error-messages.ts` holds the message of every code of the API: the landing page would load them all to show one of these.
const messages = new Map<string, () => string>([
	["identity.user.not_invited", m.err_identity_user_not_invited],
	["identity.user.deactivated", m.err_identity_user_deactivated],
]);

/** The codes that have their own message on the landing page. */
export const signInErrorCodes: readonly string[] = [...messages.keys()];

/** Why the backend refused a sign-in, in the current language. A code the landing page doesn't know shows the general message. */
export function signInErrorMessage(code: string): string {
	return (messages.get(code) ?? m.err_unknown)();
}
