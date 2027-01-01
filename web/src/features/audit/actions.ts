import { m } from "#/paraglide/messages";

/**
 * The actions the audit log records (ADR-0022), by module. A message's key is `audit_action_` and the action with its dots as underscores.
 * `AuditActionMessagesTests` (.NET) fails for an audited event without its message, and `actions.test.ts` for a message that isn't here.
 */
const actionLabels: Record<string, () => string> = {
	"identity.user.signed_in": m.audit_action_identity_user_signed_in,
	"identity.user.signed_out": m.audit_action_identity_user_signed_out,
	"tenancy.branding.changed": m.audit_action_tenancy_branding_changed,
	"organization.unit.created": m.audit_action_organization_unit_created,
	"organization.unit.changed": m.audit_action_organization_unit_changed,
	"organization.unit.moved": m.audit_action_organization_unit_moved,
	"organization.unit.archived": m.audit_action_organization_unit_archived,
	"organization.unit.head_changed":
		m.audit_action_organization_unit_head_changed,
	"organization.position.created": m.audit_action_organization_position_created,
	"organization.position.changed": m.audit_action_organization_position_changed,
	"organization.position.archived":
		m.audit_action_organization_position_archived,
	"organization.assignment.started":
		m.audit_action_organization_assignment_started,
	"organization.assignment.ended": m.audit_action_organization_assignment_ended,
	"organization.chart.imported": m.audit_action_organization_chart_imported,
	"access.role.created": m.audit_action_access_role_created,
	"access.role.changed": m.audit_action_access_role_changed,
	"access.role.deleted": m.audit_action_access_role_deleted,
	"access.role_assignment.granted":
		m.audit_action_access_role_assignment_granted,
	"access.role_assignment.changed":
		m.audit_action_access_role_assignment_changed,
	"access.role_assignment.revoked":
		m.audit_action_access_role_assignment_revoked,
	"identity.user.invited": m.audit_action_identity_user_invited,
	"identity.user.invitation_resent":
		m.audit_action_identity_user_invitation_resent,
	"identity.user.deactivated": m.audit_action_identity_user_deactivated,
	"identity.user.reactivated": m.audit_action_identity_user_reactivated,
};

/** The actions that have a name here. */
export const labelledActions: readonly string[] = Object.keys(actionLabels);

/** The modules whose actions these are, by the name that each one's page has in the menu. */
const areaLabels: Record<string, () => string> = {
	organization: m.nav_organization,
	identity: m.nav_users,
	access: m.nav_roles,
	tenancy: m.nav_settings,
};

/** The actions by area, for the filter. `area` is the first part of its actions' codes. */
export const actionAreas = Object.entries(areaLabels).map(([area, label]) => ({
	area,
	label,
	actions: labelledActions.filter((action) => action.startsWith(`${area}.`)),
}));

/** An action's name in the page's language, or its code for one that a newer server records and this page doesn't know yet. */
export function actionLabel(action: string): string {
	return actionLabels[action]?.() ?? action;
}
