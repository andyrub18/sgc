import { m } from "#/paraglide/messages";
import { ApiError } from "./errors";

/**
 * The message for each code an API call can fail with. A code's key in `messages/*.json` is `err_` and the code with its dots
 * as underscores, so a test can find each code's key (G8). Listed here rather than looked up by name, so that the bundle holds
 * only these messages. A code without an entry shows `err_unknown`.
 */
const messages = new Map<string, () => string>([
	["network.unreachable", m.err_network_unreachable],
	["validation.failed", m.err_validation_failed],
	["validation.required", m.err_validation_required],
	["validation.length", m.err_validation_length],
	["validation.range", m.err_validation_range],
	["validation.format", m.err_validation_format],
	["http.bad_request", m.err_http_bad_request],
	["http.not_found", m.err_http_not_found],
	["http.internal_server_error", m.err_http_internal_server_error],
	["http.payload_too_large", m.err_http_payload_too_large],
	["csrf.header_missing", m.err_csrf_header_missing],
	["authorization.permission_missing", m.err_authorization_permission_missing],
	["tenancy.tenant.not_found", m.err_tenancy_tenant_not_found],
	[
		"tenancy.branding.concurrent_change",
		m.err_tenancy_branding_concurrent_change,
	],
	[
		"tenancy.branding.accent_color_low_contrast",
		m.err_tenancy_branding_accent_color_low_contrast,
	],
	["identity.user.deactivated", m.err_identity_user_deactivated],
	["identity.user.not_found", m.err_identity_user_not_found],
	["identity.user.not_invited", m.err_identity_user_not_invited],
	[
		"identity.preferences.locale_not_supported",
		m.err_identity_preferences_locale_not_supported,
	],
	[
		"identity.preferences.theme_not_supported",
		m.err_identity_preferences_theme_not_supported,
	],
	["identity.provider.unavailable", m.err_identity_provider_unavailable],
	["identity.provider.user_not_found", m.err_identity_provider_user_not_found],
	["identity.provider.refused", m.err_identity_provider_refused],
	["identity.user.unknown", m.err_identity_user_unknown],
	["identity.user.email_taken", m.err_identity_user_email_taken],
	["identity.user.self_deactivation", m.err_identity_user_self_deactivation],
	["identity.user.last_tenant_admin", m.err_identity_user_last_tenant_admin],
	[
		"identity.user.already_deactivated",
		m.err_identity_user_already_deactivated,
	],
	["identity.user.not_deactivated", m.err_identity_user_not_deactivated],
	[
		"identity.invitation.language_not_enabled",
		m.err_identity_invitation_language_not_enabled,
	],
	[
		"identity.invitation.language_not_supported",
		m.err_identity_invitation_language_not_supported,
	],
	[
		"identity.invitation.file_too_large",
		m.err_identity_invitation_file_too_large,
	],
	[
		"identity.invitation.conflicting_line",
		m.err_identity_invitation_conflicting_line,
	],
	["identity.invitation.not_pending", m.err_identity_invitation_not_pending],
	["audit.entries.unreadable", m.err_audit_entries_unreadable],
	["organization.unit.not_found", m.err_organization_unit_not_found],
	[
		"organization.unit.parent_not_found",
		m.err_organization_unit_parent_not_found,
	],
	["organization.unit.code_taken", m.err_organization_unit_code_taken],
	[
		"organization.unit.parent_archived",
		m.err_organization_unit_parent_archived,
	],
	["organization.unit.archived", m.err_organization_unit_archived],
	[
		"organization.unit.move_into_own_subtree",
		m.err_organization_unit_move_into_own_subtree,
	],
	["organization.unit.not_empty", m.err_organization_unit_not_empty],
	["organization.unit.has_positions", m.err_organization_unit_has_positions],
	[
		"organization.unit.head_outside_unit",
		m.err_organization_unit_head_outside_unit,
	],
	["organization.position.not_found", m.err_organization_position_not_found],
	[
		"organization.position.reports_to_not_found",
		m.err_organization_position_reports_to_not_found,
	],
	["organization.position.code_taken", m.err_organization_position_code_taken],
	[
		"organization.position.unit_archived",
		m.err_organization_position_unit_archived,
	],
	["organization.position.archived", m.err_organization_position_archived],
	[
		"organization.position.reports_to_archived",
		m.err_organization_position_reports_to_archived,
	],
	[
		"organization.position.reporting_cycle",
		m.err_organization_position_reporting_cycle,
	],
	[
		"organization.position.has_reports",
		m.err_organization_position_has_reports,
	],
	[
		"organization.position.has_holders",
		m.err_organization_position_has_holders,
	],
	[
		"organization.assignment.not_found",
		m.err_organization_assignment_not_found,
	],
	[
		"organization.assignment.user_not_found",
		m.err_organization_assignment_user_not_found,
	],
	[
		"organization.assignment.user_deactivated",
		m.err_organization_assignment_user_deactivated,
	],
	[
		"organization.assignment.primary_exists",
		m.err_organization_assignment_primary_exists,
	],
	[
		"organization.assignment.already_holder",
		m.err_organization_assignment_already_holder,
	],
	[
		"organization.assignment.end_not_after_start",
		m.err_organization_assignment_end_not_after_start,
	],
	["organization.assignment.ended", m.err_organization_assignment_ended],
	[
		"organization.assignment.end_after_current",
		m.err_organization_assignment_end_after_current,
	],
	["csv.not_utf8", m.err_csv_not_utf8],
	["csv.empty", m.err_csv_empty],
	["csv.unterminated_quote", m.err_csv_unterminated_quote],
	["csv.misplaced_quote", m.err_csv_misplaced_quote],
	["csv.duplicate_column", m.err_csv_duplicate_column],
	["csv.missing_column", m.err_csv_missing_column],
	["csv.field_count", m.err_csv_field_count],
	["csv.too_many_rows", m.err_csv_too_many_rows],
	[
		"organization.import.file_required",
		m.err_organization_import_file_required,
	],
	[
		"organization.import.file_too_large",
		m.err_organization_import_file_too_large,
	],
	[
		"organization.import.duplicate_code",
		m.err_organization_import_duplicate_code,
	],
	["organization.import.unknown_unit", m.err_organization_import_unknown_unit],
	[
		"organization.import.unknown_position",
		m.err_organization_import_unknown_position,
	],
	["organization.import.parent_cycle", m.err_organization_import_parent_cycle],
	[
		"organization.import.reporting_cycle",
		m.err_organization_import_reporting_cycle,
	],
	["organization.import.two_heads", m.err_organization_import_two_heads],
	[
		"organization.import.user_not_found",
		m.err_organization_import_user_not_found,
	],
	[
		"organization.import.user_ambiguous",
		m.err_organization_import_user_ambiguous,
	],
	["access.role.not_found", m.err_access_role_not_found],
	["access.role.name_taken", m.err_access_role_name_taken],
	["access.role.permissions_fixed", m.err_access_role_permissions_fixed],
	["access.role.not_deletable", m.err_access_role_not_deletable],
	["access.role.permission_unknown", m.err_access_role_permission_unknown],
	[
		"access.role.permission_every_user",
		m.err_access_role_permission_every_user,
	],
	["access.role.has_assignments", m.err_access_role_has_assignments],
	["access.role_assignment.not_found", m.err_access_role_assignment_not_found],
	[
		"access.role_assignment.user_not_found",
		m.err_access_role_assignment_user_not_found,
	],
	[
		"access.role_assignment.position_not_found",
		m.err_access_role_assignment_position_not_found,
	],
	[
		"access.role_assignment.unit_not_found",
		m.err_access_role_assignment_unit_not_found,
	],
	[
		"access.role_assignment.user_deactivated",
		m.err_access_role_assignment_user_deactivated,
	],
	[
		"access.role_assignment.position_archived",
		m.err_access_role_assignment_position_archived,
	],
	[
		"access.role_assignment.unit_archived",
		m.err_access_role_assignment_unit_archived,
	],
	[
		"access.role_assignment.tenant_scope_only",
		m.err_access_role_assignment_tenant_scope_only,
	],
	[
		"access.role_assignment.already_assigned",
		m.err_access_role_assignment_already_assigned,
	],
	[
		"access.role_assignment.end_not_after_start",
		m.err_access_role_assignment_end_not_after_start,
	],
	[
		"access.role_assignment.end_in_past",
		m.err_access_role_assignment_end_in_past,
	],
	["access.role_assignment.ended", m.err_access_role_assignment_ended],
	[
		"access.role_assignment.last_admin",
		m.err_access_role_assignment_last_admin,
	],
	[
		"access.role_assignment.sub_units_without_unit",
		m.err_access_role_assignment_sub_units_without_unit,
	],
]);

/** The codes that have their own message. */
export const codesWithMessages: readonly string[] = [...messages.keys()];

/** The message key of a code: `err_` and the code with its dots as underscores. */
export function messageKey(code: string): string {
	return `err_${code.replaceAll(".", "_")}`;
}

/** The message for a code, in the current language: its own, or a general one. */
export function messageForCode(code: string): string {
	return (messages.get(code) ?? m.err_unknown)();
}

/** The message for whatever a call threw. */
export function errorMessage(error: unknown): string {
	return error instanceof ApiError
		? messageForCode(error.code)
		: m.err_unknown();
}
