import { describe, expect, it } from "vitest";
import { ApiError } from "./errors";
import { fieldErrors, firstCode } from "./form-errors";

describe("firstCode", () => {
	it.each([
		[[], undefined],
		[[undefined], undefined],
		[["validation.required", "validation.length"], "validation.required"],
		[[{ message: "validation.format" }], "validation.format"],
	])("%j → %s", (errors, code) => {
		expect(firstCode(errors)).toBe(code);
	});
});

describe("fieldErrors", () => {
	const fieldOf = { "organization.unit.code_taken": "code" };

	it("gives the API's code of each field", () => {
		const error = new ApiError(400, "validation.failed", {
			name: "validation.length",
			code: "validation.format",
		});
		expect(fieldErrors(error, fieldOf)).toEqual({
			fields: { name: "validation.length", code: "validation.format" },
		});
	});

	it("gives the code of a refusal to the field that it's about", () => {
		const error = new ApiError(409, "organization.unit.code_taken");
		expect(fieldErrors(error, fieldOf)).toEqual({
			fields: { code: "organization.unit.code_taken" },
		});
		expect(fieldErrors(error)).toBeUndefined();
	});

	it.each([
		["another refusal", new ApiError(409, "organization.unit.archived")],
		["an error of the code", new Error("bug")],
		["no error", null],
	])("gives nothing for %s", (_, error) => {
		expect(fieldErrors(error, fieldOf)).toBeUndefined();
	});
});
