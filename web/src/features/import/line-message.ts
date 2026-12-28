import { messageForCode } from "#/api/error-messages";
import { m } from "#/paraglide/messages";
import type { ImportError } from "./report";

// What the cell should hold, by column, where a form's message, "the format isn't valid", wouldn't say it.
const formatMessages = new Map<string, () => string>([
	["code", m.import_line_code],
	["parent_code", m.import_line_code],
	["unit_code", m.import_line_code],
	["reports_to_code", m.import_line_code],
	["position_code", m.import_line_code],
	["name", m.import_line_text],
	["type", m.import_line_text],
	["title", m.import_line_text],
	["first_name", m.import_line_text],
	["last_name", m.import_line_text],
	["email", m.import_line_email],
	["unit_head", m.import_line_unitHead],
	["kind", m.import_line_kind],
	["start_date", m.import_line_startDate],
]);

/** The message for an error of a file: its code's own, unless that one speaks of a form. */
export function lineMessage({ code, column }: ImportError): string {
	const message =
		code === "validation.format"
			? formatMessages.get(column ?? "")
			: // The form's message offers to replace the primary assignment, which a line can't do.
				code === "organization.assignment.primary_exists"
				? m.import_line_primary
				: undefined;
	return message?.() ?? messageForCode(code);
}
