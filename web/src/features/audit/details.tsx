import { isHexColor } from "#/lib/contrast";
import { m } from "#/paraglide/messages";
import type { AuditEntry } from "./queries";

// The actions of Phase 0 (ADR-0022). A later action shows its code until it gets a message here.
const actionLabels: Record<string, () => string> = {
	"identity.user.signed_in": m.audit_action_identity_user_signed_in,
	"identity.user.signed_out": m.audit_action_identity_user_signed_out,
	"tenancy.branding.changed": m.audit_action_tenancy_branding_changed,
};

/** An action's name in the page's language, or its code for an action the SPA doesn't know yet. */
export function actionLabel(action: string): string {
	return actionLabels[action]?.() ?? action;
}

function asObject(value: unknown): Record<string, unknown> {
	return typeof value === "object" && value !== null && !Array.isArray(value)
		? (value as Record<string, unknown>)
		: {};
}

function asText(value: unknown): string {
	if (value === null || value === undefined) return "";
	return typeof value === "object" ? JSON.stringify(value) : String(value);
}

/** What an entry's `data` says, as its action records it (F4: its members vary by action). */
export function AuditDetails({ entry }: { entry: AuditEntry }) {
	switch (entry.action) {
		case "identity.user.signed_in":
			return entry.data.firstSignIn === true ? (
				<span>{m.audit_firstSignIn()}</span>
			) : null;
		case "identity.user.signed_out":
			return null;
		case "tenancy.branding.changed":
			return <BrandingChange data={entry.data} />;
		default:
			return <OtherDetails data={entry.data} />;
	}
}

// Only the values that changed, before → after.
function BrandingChange({ data }: { data: Record<string, unknown> }) {
	const before = asObject(data.before);
	const after = asObject(data.after);
	const fields = [
		{ key: "displayName", label: m.settings_displayName() },
		{ key: "accentColor", label: m.settings_accentColor() },
	].filter(({ key }) => asText(before[key]) !== asText(after[key]));

	return (
		<dl className="grid gap-1">
			{fields.map(({ key, label }) => (
				<div key={key}>
					<dt className="text-xs text-subtle">{label}</dt>
					<dd className="flex flex-wrap items-center gap-1.5 break-all">
						<Value text={asText(before[key])} />
						<span aria-hidden="true">→</span>
						<Value text={asText(after[key])} />
					</dd>
				</div>
			))}
		</dl>
	);
}

// A color shows its swatch too.
function Value({ text }: { text: string }) {
	return (
		<span className="inline-flex items-center gap-1">
			{isHexColor(text) && (
				<span
					aria-hidden="true"
					className="inline-block h-3 w-3 rounded-sm border border-border"
					style={{ backgroundColor: text }}
				/>
			)}
			{text}
		</span>
	);
}

function OtherDetails({ data }: { data: Record<string, unknown> }) {
	const entries = Object.entries(data);
	if (entries.length === 0) return null;
	return (
		<dl className="grid gap-1 font-mono text-xs">
			{entries.map(([key, value]) => (
				<div key={key} className="break-all">
					<dt className="inline text-subtle">{key} </dt>
					<dd className="inline">{asText(value)}</dd>
				</div>
			))}
		</dl>
	);
}
