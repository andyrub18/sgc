import { describe, expect, it } from "vitest";
import { ApiError } from "./errors";
import { createQueryClient, shouldRetry } from "./query-client";

describe("shouldRetry", () => {
	it.each([0, 500, 502, 503])("retries a %i twice", (status) => {
		const error = new ApiError(status, "x");

		expect(shouldRetry(0, error)).toBe(true);
		expect(shouldRetry(1, error)).toBe(true);
		expect(shouldRetry(2, error)).toBe(false);
	});

	it.each([400, 401, 403, 404, 409, 499])("never retries a %i", (status) => {
		expect(shouldRetry(0, new ApiError(status, "x"))).toBe(false);
	});

	it("never retries an error that isn't the API's", () => {
		expect(shouldRetry(0, new SyntaxError("Unexpected token <"))).toBe(false);
		expect(shouldRetry(0, new Error("boom"))).toBe(false);
	});
});

describe("createQueryClient", () => {
	it("retries queries with shouldRetry and never retries mutations", () => {
		const defaults = createQueryClient().getDefaultOptions();

		expect(defaults.queries?.retry).toBe(shouldRetry);
		expect(defaults.mutations?.retry).toBe(false);
	});
});
