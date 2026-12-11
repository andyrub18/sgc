import { z } from "zod";
import { hasReadableText, isHexColor } from "#/lib/contrast";

// The API's rules for the branding (E2), in its order, with its codes as messages: a field shows the message of its first code.

/** 2 to 80 characters once trimmed, with no control character. */
export const displayNameSchema = z
	.string()
	.trim()
	.min(1, "validation.required")
	.min(2, "validation.length")
	.max(80, "validation.length")
	.refine((name) => !/\p{Cc}/u.test(name), "validation.format");

/** #rrggbb, with white or near-black text on it reaching 4.5:1. */
export const accentColorSchema = z
	.string()
	.min(1, "validation.required")
	.refine(isHexColor, "validation.format")
	.refine(
		(color) => !isHexColor(color) || hasReadableText(color),
		"tenancy.branding.accent_color_low_contrast",
	);
