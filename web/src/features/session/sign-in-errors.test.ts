import { afterEach, describe, expect, it } from "vitest";
import { messageForCode } from "#/api/error-messages";
import { baseLocale, locales, overwriteGetLocale } from "#/paraglide/runtime";
import { signInErrorCodes, signInErrorMessage } from "./sign-in-errors";

describe("the landing page's sign-in errors", () => {
	afterEach(() => overwriteGetLocale(() => baseLocale));

	it.each(locales)("say what the rest of the app says, in %s", (locale) => {
		overwriteGetLocale(() => locale);

		expect(signInErrorCodes).toHaveLength(2);
		for (const code of signInErrorCodes) {
			expect(signInErrorMessage(code)).toBe(messageForCode(code));
			expect(signInErrorMessage(code)).not.toBe(messageForCode("unknown"));
		}
	});

	it("are the general message for any other code", () => {
		expect(signInErrorMessage("access.role.not_found")).toBe(
			messageForCode("unknown"),
		);
	});
});
