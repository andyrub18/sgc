import { describe, expect, it } from "vitest";
import { ApiError, toApiError } from "./errors";

describe("toApiError", () => {
	it("reads a problem's code and detail", () => {
		const error = toApiError(404, {
			status: 404,
			code: "tenancy.tenant.not_found",
			detail: "No active tenant.",
		});

		expect(error).toBeInstanceOf(ApiError);
		expect(error).toBeInstanceOf(Error);
		expect(error.name).toBe("ApiError");
		expect(error.status).toBe(404);
		expect(error.code).toBe("tenancy.tenant.not_found");
		expect(error.detail).toBe("No active tenant.");
		expect(error.message).toBe("No active tenant.");
		expect(error.fieldErrors).toEqual({});
	});

	it("uses the code as the message when the problem has no detail", () => {
		const error = toApiError(409, {
			code: "tenancy.branding.concurrent_change",
			detail: 42,
		});

		expect(error.detail).toBeUndefined();
		expect(error.message).toBe("tenancy.branding.concurrent_change");
	});

	it("keeps one code per invalid field", () => {
		const error = toApiError(400, {
			code: "validation.failed",
			errors: {
				displayName: ["validation.required"],
				accentColor: ["tenancy.branding.accent_color_low_contrast", "x"],
			},
		});

		expect(error.code).toBe("validation.failed");
		expect(error.fieldErrors).toEqual({
			displayName: "validation.required",
			accentColor: "tenancy.branding.accent_color_low_contrast",
		});
	});

	it("skips field errors that aren't codes", () => {
		const error = toApiError(400, {
			code: "validation.failed",
			errors: {
				a: [],
				b: [7],
				c: "validation.length",
				d: null,
				e: ["validation.range"],
			},
		});

		expect(error.fieldErrors).toEqual({ e: "validation.range" });
	});

	it.each([
		["a list", { code: "validation.failed", errors: ["validation.required"] }],
		["null", { code: "validation.failed", errors: null }],
		["a string", { code: "validation.failed", errors: "validation.required" }],
	])("reads no field errors from %s", (_, body) => {
		expect(toApiError(400, body).fieldErrors).toEqual({});
	});

	it.each([
		["an HTML page", "<html>Bad gateway</html>"],
		["no body", undefined],
		["null", null],
		["an object without a code", { title: "Not Found", status: 404 }],
		["a code that isn't text", { code: 404 }],
	])("gives http.error for %s", (_, body) => {
		const error = toApiError(502, body);

		expect(error.status).toBe(502);
		expect(error.code).toBe("http.error");
		expect(error.fieldErrors).toEqual({});
		expect(error.detail).toBeUndefined();
	});
});
