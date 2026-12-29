import { z } from "zod";

// The API's rules for a line of text, in its order, with its codes as messages: a field shows the message of its first code.

/** At most `maxLength` characters once trimmed, with no control character, such as a line break. It may be empty. */
export const optionalLineSchema = (maxLength: number) =>
	z
		.string()
		.trim()
		.max(maxLength, "validation.length")
		.refine((text) => !/\p{Cc}/u.test(text), "validation.format");

/** The same, with 1 character at least. */
export const lineSchema = (maxLength: number) =>
	z
		.string()
		.trim()
		.min(1, "validation.required")
		.pipe(optionalLineSchema(maxLength));
