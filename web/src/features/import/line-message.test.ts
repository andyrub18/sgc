import { afterEach, describe, expect, it } from "vitest";
import { baseLocale, overwriteGetLocale } from "#/paraglide/runtime";
import en from "../../../messages/en.json";
import fr from "../../../messages/fr.json";
import ht from "../../../messages/ht.json";
import { fileColumns, importFiles } from "./files";
import { lineMessage } from "./line-message";

const files = { fr, ht, en };

/** Every code that an import's report can hold (B7, B8 and D7). */
const codes = [
	"csv.not_utf8",
	"csv.empty",
	"csv.unterminated_quote",
	"csv.misplaced_quote",
	"csv.duplicate_column",
	"csv.missing_column",
	"csv.field_count",
	"csv.too_many_rows",
	"validation.required",
	"validation.length",
	"validation.format",
	"validation.range",
	"organization.import.duplicate_code",
	"organization.import.unknown_unit",
	"organization.import.unknown_position",
	"organization.import.parent_cycle",
	"organization.import.reporting_cycle",
	"organization.import.two_heads",
	"organization.import.user_not_found",
	"organization.import.user_ambiguous",
	"organization.unit.too_deep",
	"organization.assignment.already_holder",
	"organization.assignment.user_deactivated",
	"organization.assignment.primary_exists",
	"identity.invitation.language_not_enabled",
	"identity.invitation.language_not_supported",
	"identity.invitation.conflicting_line",
	"identity.provider.unavailable",
	"identity.provider.refused",
	"identity.user.email_taken",
];

describe("the message for an error of a file", () => {
	afterEach(() => overwriteGetLocale(() => baseLocale));

	it.each([
		"fr",
		"ht",
		"en",
	] as const)("exists for each code, in %s", (locale) => {
		overwriteGetLocale(() => locale);

		const unknown = codes.filter(
			(code) =>
				lineMessage({ file: "people", line: 2, column: null, code }) ===
				files[locale].err_unknown,
		);

		expect(unknown).toEqual([]);
	});

	it("says what a cell should hold, for each column but the language, which has its own codes", () => {
		const columns = importFiles.flatMap((file) =>
			fileColumns[file].map(([column]) => ({ file, column })),
		);
		const withoutOne = columns.filter(
			({ file, column }) =>
				lineMessage({ file, line: 2, column, code: "validation.format" }) ===
				fr.err_validation_format,
		);

		expect(withoutOne).toEqual([{ file: "people", column: "language" }]);
		expect(
			lineMessage({
				file: "people",
				line: 2,
				column: "start_date",
				code: "validation.format",
			}),
		).toBe(fr.import_line_startDate);
	});

	it("doesn't offer to replace a primary assignment, which a line can't do", () => {
		expect(
			lineMessage({
				file: "people",
				line: 2,
				column: "kind",
				code: "organization.assignment.primary_exists",
			}),
		).toBe(fr.import_line_primary);
	});
});
