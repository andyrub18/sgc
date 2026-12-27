import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { afterEach, describe, expect, it } from "vitest";
import { baseLocale, overwriteGetLocale } from "#/paraglide/runtime";
import en from "../../messages/en.json";
import fr from "../../messages/fr.json";
import ht from "../../messages/ht.json";
import {
	clientErrorCodes,
	errorMessage,
	messageForCode,
	messageKey,
} from "./error-messages";
import { ApiError } from "./errors";
import { serverErrorMessages } from "./server-error-messages";

const files: Record<string, Record<string, string>> = { fr, en, ht };

const codesWithMessages = [...clientErrorCodes, ...serverErrorMessages.keys()];

// Not `new URL(…, import.meta.url)`: Vite turns that into the URL it serves the file at.
const src = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");

describe("error messages", () => {
	afterEach(() => overwriteGetLocale(() => baseLocale));

	it("turns a code into its message key", () => {
		expect(messageKey("tenancy.branding.concurrent_change")).toBe(
			"err_tenancy_branding_concurrent_change",
		);
		expect(messageKey("network.unreachable")).toBe("err_network_unreachable");
	});

	it("gives no two codes the same key", () => {
		const keys = codesWithMessages.map(messageKey);

		expect(new Set(keys).size).toBe(keys.length);
	});

	it.each(
		Object.keys(files),
	)("has, in %s, a message for each code and a code for each error message", (locale) => {
		const errorKeys = Object.keys(files[locale]).filter((key) =>
			key.startsWith("err_"),
		);

		expect(errorKeys.sort()).toEqual(
			["err_unknown", ...codesWithMessages.map(messageKey)].sort(),
		);
	});

	it.each(
		Object.keys(files),
	)("shows each code's own message in %s", (locale) => {
		overwriteGetLocale(() => locale as "fr");

		for (const code of codesWithMessages) {
			expect(messageForCode(code)).toBe(files[locale][messageKey(code)]);
		}
		expect(messageForCode("documents.version.not_editable")).toBe(
			files[locale].err_unknown,
		);
	});

	it("have, with the page, the message of each code that a form gives itself", () => {
		const schemas = readdirSync(src, { recursive: true, encoding: "utf8" })
			.filter((file) => path.basename(file) === "schemas.ts")
			.map((file) => readFileSync(path.join(src, file), "utf8"));
		const codes = schemas.flatMap((source) =>
			[...source.matchAll(/"([a-z_]+(?:\.[a-z0-9_]+)+)"/g)].map(
				([, code]) => code,
			),
		);

		expect(codes).toContain("validation.required");
		expect(codes.filter((code) => !clientErrorCodes.includes(code))).toEqual(
			[],
		);
	});

	it("shows the message of an API error's code", () => {
		expect(
			errorMessage(new ApiError(409, "tenancy.branding.concurrent_change")),
		).toBe(fr.err_tenancy_branding_concurrent_change);
	});

	it("shows the general message for an unknown code or another error", () => {
		expect(errorMessage(new ApiError(418, "http.im_a_teapot"))).toBe(
			fr.err_unknown,
		);
		expect(errorMessage(new SyntaxError("Unexpected token <"))).toBe(
			fr.err_unknown,
		);
		expect(errorMessage(undefined)).toBe(fr.err_unknown);
	});
});
