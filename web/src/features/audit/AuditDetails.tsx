import type { ReactNode } from "react";
import Disclosure from "#/components/Disclosure";
import { roleScope } from "#/features/roles/held-roles";
import { permissionLabels } from "#/features/roles/permission-labels";
import { languageNames } from "#/features/users/language-names";
import { isHexColor } from "#/lib/contrast";
import { formatDateTime, formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import type { AuditEntry } from "./queries";

type Data = Record<string, unknown>;

/** A member of a fact's data: what it's called, and how its value reads, `null` included. */
type Field = {
	key: string;
	label: () => string;
	show: (value: unknown) => ReactNode;
};

/** How the details of an action read. Ids stay out: what they name comes with its name at the time. */
type Fact = {
	/** The data as the fields below take it, where its members aren't theirs already. */
	read?: (data: Data) => Data;
	/** What the fact says. A member that the entry doesn't have isn't shown: a fact's data gains members over time (ADR-0022). */
	values?: readonly Field[];
	/** What may differ between the data's `before` and `after`: only what does is shown. */
	changes?: readonly Field[];
	/** What comes under the fields. */
	rest?: (data: Data) => ReactNode;
};

// The data of an entry that the database or a newer server wrote: a member that isn't what the page expects must never break the page.
function asObject(value: unknown): Data {
	return typeof value === "object" && value !== null && !Array.isArray(value)
		? (value as Data)
		: {};
}

function asText(value: unknown): string {
	if (value === null || value === undefined) return "";
	return typeof value === "object" ? JSON.stringify(value) : String(value);
}

const asNames = (value: unknown): string[] =>
	Array.isArray(value) ? value.map(asText) : [];

/** A text as it is, or a dash when it's empty. */
const text = (value: unknown) => asText(value) || "—";

/** A unit, a position or a person by their name, with the code if they have one: two can have the same name. */
function named(value: unknown): string {
	const { name, title, code } = asObject(value);
	const shown = asText(name ?? title);
	return code ? `${shown} (${asText(code)})` : shown;
}

const namedOr = (none: () => string) => (value: unknown) =>
	value === null ? none() : named(value);

function date(value: unknown): string {
	const iso = asText(value);
	return Number.isNaN(Date.parse(iso))
		? iso
		: formatDateTime(iso, getLocale(), "short");
}

const end = (value: unknown) =>
	value === null ? m.audit_noEnd() : date(value);

/** One of a few values by its name, or as it is when this page doesn't know it. */
const oneOf = (names: Record<string, () => string>) => (value: unknown) =>
	names[asText(value)]?.() ?? text(value);

const permissions = (value: unknown) =>
	permissionLabels(asNames(value)).join(", ") || m.roles_noPermission();

type Counts = Record<"created" | "updated" | "unchanged", string>;

const counts = (message: (rows: Counts) => string) => (value: unknown) => {
	const { created, updated, unchanged } = asObject(value);
	const count = (rows: unknown) => formatNumber(Number(rows), getLocale());
	return message({
		created: count(created),
		updated: count(updated),
		unchanged: count(unchanged),
	});
};

function color(value: unknown): ReactNode {
	const hex = asText(value);
	return (
		<span className="inline-flex items-center gap-1">
			{isHexColor(hex) && (
				<span
					aria-hidden="true"
					className="inline-block h-3 w-3 rounded-sm border border-border"
					style={{ backgroundColor: hex }}
				/>
			)}
			{hex}
		</span>
	);
}

const field = (
	key: string,
	label: () => string,
	show: Field["show"] = text,
): Field => ({ key, label, show });

const name = field("name", m.organization_name);
const code = field("code", m.organization_code);
const type = field("type", m.organization_type);
const title = field("title", m.organization_positionTitle);
const description = field("description", m.roles_description);
const unit = field("unit", m.organization_unit, named);
const position = field("position", m.users_position, named);
const person = field("person", m.organization_person, named);
const startsAt = field("startsAt", m.organization_starts, date);
const endsAt = field("endsAt", m.organization_ends, end);
const validFrom = field("validFrom", m.organization_starts, date);
const validTo = field("validTo", m.organization_ends, end);
const parent = field(
	"parent",
	m.audit_parent,
	namedOr(m.organization_topLevel),
);
const head = field("head", m.organization_head, namedOr(m.organization_none));
const reportsTo = field(
	"reportsTo",
	m.organization_reportsTo,
	namedOr(m.organization_none),
);
const kind = field(
	"kind",
	m.organization_kind,
	oneOf({ primary: m.organization_primary, acting: m.organization_acting }),
);
const status = field(
	"status",
	m.audit_status,
	oneOf({
		active: m.users_active,
		invited: m.users_invited,
		deactivated: m.organization_deactivated,
	}),
);
const scope = field("scope", m.roles_where, (value) => {
	const given = asObject(value);
	return roleScope({
		unit:
			given.unit === null
				? null
				: { id: "", code: "", name: named(given.unit) },
		includeSubUnits: given.includeSubUnits === true,
	});
});

/** The fact's `before` and `after` are the field's own values. */
const readAs =
	({ key }: Field) =>
	({ before, after }: Data): Data => ({
		before: { [key]: before },
		after: { [key]: after },
	});

const note = (shown: boolean, message: () => string) =>
	shown && <p>{message()}</p>;

/** An end that is the start: the assignment was withdrawn before it gave anything. */
const withdrawn = (data: Data, start: Field, end: Field) =>
	note(
		asText(data[start.key]) !== "" &&
			data[start.key] === asObject(data.after)[end.key],
		m.audit_neverTookEffect,
	);

const ofSgc = ({ templateKey }: Data) =>
	note(typeof templateKey === "string", m.audit_roleOfSgc);

/** A role assignment, with what it gives the role to under its own name: a person or a position. */
const readAssignment = (data: Data): Data => ({
	...data,
	[asObject(data.principal).type === "position" ? position.key : person.key]:
		data.principal,
	scope: { unit: data.unit, includeSubUnits: data.includeSubUnits },
});
const assignment = [person, position, scope, validFrom];
const endOfAssignment: Fact = {
	read: readAssignment,
	values: assignment,
	changes: [validTo],
	rest: (data) => withdrawn(data, validFrom, validTo),
};

/** The permissions a role gained and lost. `undefined` when there's none, so it isn't shown. */
function readRoleChange(data: Data): Data {
	const before = asNames(asObject(data.before).permissions);
	const after = asNames(asObject(data.after).permissions);
	const only = (names: string[], others: string[]) => {
		const left = names.filter((name) => !others.includes(name));
		return left.length > 0 ? left : undefined;
	};
	return {
		...data,
		added: only(after, before),
		removed: only(before, after),
	};
}

const roleDetails = [
	description,
	field("permissions", m.roles_permissions, permissions),
];

const importedFiles = [
	field("units", m.import_units, counts(m.audit_fileCounts)),
	field("positions", m.import_positions, counts(m.audit_fileCounts)),
	field("people", m.import_people, counts(m.audit_peopleCounts)),
];

/** The files the import had: the others are `null`, and a fact from before the people file has none. */
const readImport = (data: Data): Data =>
	Object.fromEntries(Object.entries(data).filter(([, file]) => file !== null));

/** Each file's hash: whoever kept the file can show that it's the one imported. */
function FileHashes({ data }: { data: Data }) {
	return (
		<Disclosure summary={m.audit_fileHashes()}>
			<dl className="grid gap-1">
				{importedFiles
					.filter(({ key }) => data[key] !== undefined)
					.map(({ key, label }) => (
						<Line key={key} label={label()}>
							<code className="break-all font-mono text-xs">
								{text(asObject(data[key]).sha256)}
							</code>
						</Line>
					))}
			</dl>
		</Disclosure>
	);
}

const facts: Record<string, Fact> = {
	"identity.user.signed_in": {
		rest: ({ firstSignIn }) => note(firstSignIn === true, m.audit_firstSignIn),
	},
	"identity.user.signed_out": {},
	"identity.user.invited": {
		values: [field("language", m.users_language, oneOf(languageNames))],
		rest: ({ existingAccount }) =>
			note(existingAccount === true, m.audit_existingAccount),
	},
	"identity.user.invitation_resent": {},
	"identity.user.deactivated": {
		read: ({ previousStatus }) => ({
			before: { status: previousStatus },
			after: { status: "deactivated" },
		}),
		changes: [status],
	},
	"identity.user.reactivated": {
		read: (data) => ({
			before: { status: "deactivated" },
			after: { status: data.status },
		}),
		changes: [status],
	},
	"tenancy.branding.changed": {
		changes: [
			field("displayName", m.settings_displayName),
			field("accentColor", m.settings_accentColor, color),
		],
	},
	"organization.unit.created": { values: [parent, code, type] },
	"organization.unit.changed": { changes: [name, code, type] },
	"organization.unit.moved": { read: readAs(parent), changes: [parent] },
	"organization.unit.archived": { values: [code] },
	"organization.unit.head_changed": { read: readAs(head), changes: [head] },
	"organization.position.created": { values: [unit, code, reportsTo] },
	"organization.position.changed": {
		changes: [title, code, unit, reportsTo],
	},
	"organization.position.archived": { values: [unit, code] },
	"organization.assignment.started": {
		values: [position, unit, kind, startsAt, endsAt],
	},
	"organization.assignment.ended": {
		values: [position, unit, kind, startsAt],
		changes: [endsAt],
		rest: (data) => (
			<>
				{withdrawn(data, startsAt, endsAt)}
				{note(typeof data.replacedBy === "string", m.audit_replaced)}
			</>
		),
	},
	"organization.chart.imported": {
		read: readImport,
		values: importedFiles,
		rest: (data) => <FileHashes data={data} />,
	},
	"access.role.created": { values: roleDetails, rest: ofSgc },
	"access.role.changed": {
		read: readRoleChange,
		values: [
			field("added", m.audit_permissionsAdded, permissions),
			field("removed", m.audit_permissionsRemoved, permissions),
		],
		changes: [name, description],
	},
	"access.role.deleted": { values: roleDetails, rest: ofSgc },
	"access.role_assignment.granted": {
		read: readAssignment,
		values: [...assignment, validTo],
	},
	"access.role_assignment.changed": endOfAssignment,
	"access.role_assignment.revoked": endOfAssignment,
};

/**
 * What an entry's `data` says, as its action records it (F4: its members vary by action). It loads after the page, which is near its limit
 * (`docs/UI.md`, Performance Budget). An action this page doesn't know shows its data as it is.
 */
export default function AuditDetails({ entry }: { entry: AuditEntry }) {
	const fact = facts[entry.action];
	if (!fact) return <OtherDetails data={entry.data} />;

	const { values = [], changes = [], rest, read = (data) => data } = fact;
	const data = read(entry.data);
	const before = asObject(data.before);
	const after = asObject(data.after);
	const lines = [
		...values
			.filter(({ key }) => data[key] !== undefined)
			.map(({ key, label, show }) => (
				<Line key={key} label={label()}>
					{show(data[key])}
				</Line>
			)),
		...changes
			.filter(
				({ key }) => JSON.stringify(before[key]) !== JSON.stringify(after[key]),
			)
			.map(({ key, label, show }) => (
				<Line key={key} label={label()}>
					{show(before[key])}{" "}
					<span role="img" aria-label={m.audit_becomes()}>
						→
					</span>{" "}
					{show(after[key])}
				</Line>
			)),
	];
	const more = rest?.(data);
	// Nothing at all, so that the cell is empty.
	if (lines.length === 0 && !more) return null;
	return (
		<div className="grid min-w-0 gap-1">
			{lines.length > 0 && <dl className="grid gap-1">{lines}</dl>}
			{more}
		</div>
	);
}

function Line({ label, children }: { label: string; children: ReactNode }) {
	return (
		<div className="flex flex-wrap items-baseline gap-x-2">
			<dt className="text-xs text-subtle">{label}</dt>
			<dd className="min-w-0 wrap-anywhere">{children}</dd>
		</div>
	);
}

function OtherDetails({ data }: { data: Data }) {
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
