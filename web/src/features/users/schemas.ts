import { z } from "zod";

// The API's rules for an invited user (D3), in its order, with its codes as messages: a field shows the message of its first code.

// The part before the `@`: words of these characters, between dots.
const word = "[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+";
// Each part of the domain: letters, accented ones too up to U+017F but for `İ`, digits, and hyphens inside.
const letter =
	"A-Za-z0-9\\u00C0-\\u00D6\\u00D8-\\u00F6\\u00F8-\\u012F\\u0131-\\u017F";
const label = `[${letter}](?:[${letter}-]{0,61}[${letter}])?`;
const address = new RegExp(
	`^(?=[^@]{1,64}@)${word}(?:\\.${word})*@${label}(?:\\.${label})+$`,
);

/** An email address, with or without spaces around it, as `EmailAddress.IsValid` accepts it. */
export const emailSchema = z
	.string()
	.trim()
	.min(1, "validation.required")
	.max(255, "validation.length")
	.regex(address, "validation.format");

/** A first or last name: 1 to 100 characters, none of those that the identity provider refuses. */
export const personNameSchema = z
	.string()
	.trim()
	.min(1, "validation.required")
	.max(100, "validation.length")
	.regex(
		/^[^<>&"$%!#?§;*~/\\|^=[\]{}()\p{Cc}\u2028\u2029]+$/u,
		"validation.format",
	);
