import { describe, expect, it } from "vitest";
import { ApiError } from "./errors";
import { fieldErrors, firstCode, shownFieldErrors } from "./form-errors";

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

describe("shownFieldErrors", () => {
	const fieldOf = { "access.role.not_found": "roleId" };
	const missing = new ApiError(404, "access.role.not_found");
	const invalid = new ApiError(400, "validation.failed", {
		roleId: "validation.required",
		unitId: "validation.required",
	});

	it("gives the codes of the fields that the form shows", () => {
		expect(shownFieldErrors(missing, fieldOf, ["roleId"])).toEqual({
			fields: { roleId: "access.role.not_found" },
		});
	});

	it("gives nothing when a field that the user can't see has one", () => {
		expect(shownFieldErrors(missing, fieldOf, ["unitId"])).toBeUndefined();
		expect(shownFieldErrors(invalid, fieldOf, ["unitId"])).toBeUndefined();
		expect(shownFieldErrors(new Error("bug"), fieldOf, [])).toBeUndefined();
	});
});
