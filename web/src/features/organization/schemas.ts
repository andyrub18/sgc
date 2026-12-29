import { z } from "zod";
import { lineSchema } from "#/api/line-schema";

// The API's rules for an org unit (B2), a position (B3) and an assignment (B4), in its order, with its codes as messages:
// a field shows the message of its first code.

/** 1 to 32 letters without accents, digits, `-` or `_`. The form sends it without the spaces around it, which the API refuses. */
export const codeSchema = z
	.string()
	.trim()
	.min(1, "validation.required")
	.max(32, "validation.length")
	.regex(/^[A-Za-z0-9_-]+$/, "validation.format");

export const unitNameSchema = lineSchema(150);
export const unitTypeSchema = lineSchema(50);
export const positionTitleSchema = lineSchema(150);

/** An instant, or `null` for none: not a date half typed (`incompleteDateTime`). */
export const instantSchema = z.iso.datetime("validation.format").nullable();
