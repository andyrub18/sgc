import { useForm } from "@tanstack/react-form";
import { useQuery } from "@tanstack/react-query";
import { useId, useState } from "react";
import { fieldErrors, firstCode, shownFieldErrors } from "#/api/form-errors";
import CheckboxField from "#/components/CheckboxField";
import ConfirmDialog from "#/components/ConfirmDialog";
import DateTimeField from "#/components/DateTimeField";
import DialogForm from "#/components/DialogForm";
import ErrorNotice from "#/components/ErrorNotice";
import Modal from "#/components/Modal";
import type { PickerOption } from "#/components/Picker";
import RadioField from "#/components/RadioField";
import { OrgUnitPicker } from "#/features/organization/OrgUnitPicker";
import { PositionPicker } from "#/features/organization/PositionPicker";
import { instantSchema } from "#/features/organization/schemas";
import { UserPicker } from "#/features/users/UserPicker";
import { m } from "#/paraglide/messages";
import { AssignmentTerms } from "./AssignmentTerms";
import {
	type AssignmentAction,
	assignmentActionTitle,
} from "./assignment-actions";
import {
	useAssignRole,
	useChangeAssignmentEnd,
	useRevokeAssignment,
} from "./changes";
import NoEffect from "./NoEffect";
import {
	permissionsQuery,
	type Role,
	type RoleAssignment,
	rolesQuery,
} from "./queries";
import { RolePicker } from "./RolePicker";

type DialogProps = {
	title: string;
	onClose: () => void;
	onDone: () => void;
};

/** The dialog of an action on a role assignment. It loads when it opens: its forms are too heavy for the pages (`docs/UI.md`). */
export default function AssignmentDialog({
	action,
	...rest
}: Omit<DialogProps, "title"> & { action: AssignmentAction }) {
	const props = { ...rest, title: assignmentActionTitle(action) };
	switch (action.kind) {
		case "assignRole":
		case "assignTo":
			return <Assign action={action} {...props} />;
		case "changeEnd":
			return <ChangeEnd assignment={action.assignment} {...props} />;
		case "revoke":
			return <Revoke assignment={action.assignment} {...props} />;
	}
}

// The fields have the API's names, which its refusals use.
type AssignmentValues = {
	roleId: PickerOption | null;
	principalType: RoleAssignment["principal"]["type"];
	principalId: PickerOption | null;
	/** Nothing until the user chooses, so that nobody gives a role on the whole organization by accident (project owner, 2026-12-29). */
	scope: "everywhere" | "unit" | null;
	unitId: PickerOption | null;
	includeSubUnits: boolean;
	/** Now with `null`. */
	validFrom: string | null;
	/** No end with `null`. */
	validTo: string | null;
};

/** The refusals that are about one field, not about the whole form. */
const fieldOf = {
	"access.role.not_found": "roleId",
	"access.role_assignment.user_not_found": "principalId",
	"access.role_assignment.user_deactivated": "principalId",
	"access.role_assignment.position_not_found": "principalId",
	"access.role_assignment.position_archived": "principalId",
	"access.role_assignment.unit_not_found": "unitId",
	"access.role_assignment.unit_archived": "unitId",
	"access.role_assignment.end_not_after_start": "validTo",
	"access.role_assignment.end_in_past": "validTo",
};
const required = (value: unknown) =>
	value === null ? "validation.required" : undefined;

type AssignProps = DialogProps & {
	action: Extract<AssignmentAction, { kind: "assignRole" | "assignTo" }>;
};

/** Gives a role: the one whose page this is, to a position or a person, or one to choose, to the person or the position whose page this is. */
function Assign({ title, action, onClose, onDone }: AssignProps) {
	const recipient = action.kind === "assignTo" ? action.recipient : null;
	const ownUnit = recipient?.type === "position" ? recipient.unit : null;
	const assign = useAssignRole();
	const [error, setError] = useState<Error | null>(null);
	// The picker's own list, which says more about the role than its name.
	const { data: roles } = useQuery({
		...rolesQuery,
		enabled: recipient !== null,
	});
	const roleOf = (chosen: PickerOption | null) =>
		action.kind === "assignRole"
			? action.role
			: roles?.find(({ id }) => id === chosen?.id);
	const defaultValues: AssignmentValues = {
		roleId: null,
		// A position keeps its roles when its holder changes (ADR-0007).
		principalType: "position",
		principalId: null,
		scope: null,
		// What a position's role is most often about: its own unit, and those under it.
		unitId: ownUnit && { id: ownUnit.id, label: ownUnit.name },
		includeSubUnits: ownUnit !== null,
		validFrom: null,
		validTo: null,
	};
	const form = useForm({
		defaultValues,
		canSubmitWhenInvalid: true,
		validators: {
			onSubmitAsync: async ({ value }) => {
				const role = roleOf(value.roleId);
				const principal = recipient ?? {
					type: value.principalType,
					id: value.principalId?.id,
				};
				// The fields have said what's missing.
				if (role === undefined || principal.id === undefined) return undefined;
				const unit = value.scope === "unit" ? value.unitId : null;
				setError(null);
				try {
					await assign.mutateAsync(
						{
							roleId: role.id,
							principalType: principal.type,
							principalId: principal.id,
							unitId: unit?.id ?? null,
							includeSubUnits: unit !== null && value.includeSubUnits,
							validFrom: value.validFrom,
							validTo: value.validTo,
						},
						{ onSuccess: onDone },
					);
					return undefined;
				} catch (reason) {
					const refused = shownFieldErrors(reason, fieldOf, [
						recipient === null ? "principalId" : "roleId",
						"unitId",
						"validFrom",
						"validTo",
					]);
					if (refused === undefined) setError(reason as Error);
					return refused;
				}
			},
		},
	});

	return (
		<Modal title={title} onClose={onClose}>
			<DialogForm
				onSubmit={form.handleSubmit}
				error={error}
				submitLabel={m.roles_assignSubmit()}
				onCancel={onClose}
			>
				{recipient === null ? (
					<>
						<form.Field name="principalType">
							{(field) => (
								<RadioField
									name="role-assignment-to"
									label={m.roles_toWhom()}
									options={[
										{
											value: "position",
											label: m.roles_aPosition(),
											detail: m.roles_aPositionHint(),
										},
										{
											value: "user",
											label: m.roles_aPerson(),
											detail: m.roles_aPersonHint(),
										},
									]}
									value={field.state.value}
									onChange={(type) => {
										field.handleChange(type);
										form.setFieldValue("principalId", null);
									}}
								/>
							)}
						</form.Field>
						<form.Subscribe selector={({ values }) => values.principalType}>
							{(type) => (
								<form.Field
									name="principalId"
									validators={{ onSubmit: ({ value }) => required(value) }}
								>
									{(field) => {
										const Principal =
											type === "position" ? PositionPicker : UserPicker;
										return (
											<Principal
												id="role-assignment-principal"
												label={
													type === "position"
														? m.users_position()
														: m.organization_person()
												}
												error={firstCode(field.state.meta.errors)}
												value={field.state.value}
												onChange={field.handleChange}
											/>
										);
									}}
								</form.Field>
							)}
						</form.Subscribe>
					</>
				) : (
					<form.Field
						name="roleId"
						validators={{ onSubmit: ({ value }) => required(value) }}
					>
						{(field) => (
							<RolePicker
								id="role-assignment-role"
								label={m.roles_role()}
								error={firstCode(field.state.meta.errors)}
								value={field.state.value}
								onChange={(chosen) => {
									field.handleChange(chosen);
									if (
										roleOf(chosen)?.isBuiltIn &&
										form.getFieldValue("scope") === "unit"
									) {
										form.setFieldValue("scope", null);
									}
								}}
							/>
						)}
					</form.Field>
				)}
				<form.Subscribe selector={({ values }) => values}>
					{({ roleId, scope }) => {
						const role = roleOf(roleId);
						return (
							<div className="grid gap-3">
								<form.Field
									name="scope"
									validators={{ onSubmit: ({ value }) => required(value) }}
								>
									{(field) => (
										<RadioField
											name="role-assignment-scope"
											label={m.roles_where()}
											hint={
												role?.isBuiltIn ? m.roles_everywhereOnly() : undefined
											}
											error={firstCode(field.state.meta.errors)}
											options={[
												{ value: "everywhere", label: m.roles_everywhere() },
												// The API refuses the administrator role on a unit (ADR-0028).
												...(role?.isBuiltIn
													? []
													: [
															{
																value: "unit" as const,
																label: m.roles_oneUnit(),
															},
														]),
											]}
											value={field.state.value}
											onChange={field.handleChange}
										/>
									)}
								</form.Field>
								{/* Always a field of the form, or its last error would keep the form from being sent once it's gone. */}
								<form.Field
									name="unitId"
									validators={{
										onSubmit: ({ value, fieldApi }) =>
											fieldApi.form.getFieldValue("scope") === "unit"
												? required(value)
												: undefined,
									}}
								>
									{(field) =>
										scope === "unit" && (
											<OrgUnitPicker
												id="role-assignment-unit"
												label={m.organization_unit()}
												error={firstCode(field.state.meta.errors)}
												value={field.state.value}
												onChange={field.handleChange}
											/>
										)
									}
								</form.Field>
								{scope === "unit" && (
									<form.Field name="includeSubUnits">
										{(field) => (
											<CheckboxField
												checked={field.state.value}
												onChange={field.handleChange}
											>
												{m.roles_subUnits()}
											</CheckboxField>
										)}
									</form.Field>
								)}
								<NothingThere role={scope === "unit" ? role : undefined} />
							</div>
						);
					}}
				</form.Subscribe>
				<form.Field name="validFrom" validators={{ onSubmit: instantSchema }}>
					{(field) => (
						<DateTimeField
							id="role-assignment-start"
							label={m.organization_starts()}
							hint={m.organization_startsHint()}
							error={firstCode(field.state.meta.errors)}
							value={field.state.value}
							onChange={field.handleChange}
						/>
					)}
				</form.Field>
				<form.Field name="validTo" validators={{ onSubmit: instantSchema }}>
					{(field) => (
						<DateTimeField
							id="role-assignment-end"
							label={m.organization_ends()}
							hint={m.organization_endsHint()}
							error={firstCode(field.state.meta.errors)}
							value={field.state.value}
							onChange={field.handleChange}
						/>
					)}
				</form.Field>
			</DialogForm>
		</Modal>
	);
}

/** What the role gives nothing of on a unit, before it's given there: the API accepts it (ADR-0028). `role` once it's chosen, with a unit. */
function NothingThere({ role }: { role: Role | undefined }) {
	const { data: catalog, error, refetch } = useQuery(permissionsQuery);
	const none =
		role && catalog
			? catalog.items
					.filter(
						({ name, reach }) =>
							reach === "tenant" && role.permissions.includes(name),
					)
					.map(({ name }) => name)
			: [];
	if (role && !catalog && error) {
		return <ErrorNotice error={error} onRetry={() => void refetch()} />;
	}
	return (
		// Always there, or a screen reader wouldn't read its first text.
		<div
			role="status"
			className={
				none.length > 0
					? "rounded-lg bg-surf2 px-3 py-2 wrap-anywhere text-text-col"
					: "sr-only"
			}
		>
			{none.length > 0 && <NoEffect permissions={none} />}
		</div>
	);
}

type OneAssignmentProps = DialogProps & { assignment: RoleAssignment };

/** Which assignment the dialog is about: who has the role, where and when. A position has its unit: another may have the same title. */
function Summary({ assignment }: Pick<OneAssignmentProps, "assignment">) {
	const { principal, role } = assignment;
	return (
		<div className="rounded-lg border border-border px-3 py-2 wrap-anywhere text-sm text-text-col">
			<p className="font-semibold">{principal.name}</p>
			{principal.type === "position" && (
				<p className="text-xs text-muted">
					{m.roles_position({
						code: principal.code ?? "",
						unit: principal.unit?.name ?? "",
					})}
				</p>
			)}
			<p className="mt-1 font-semibold">{role.name}</p>
			<AssignmentTerms assignment={assignment} />
		</div>
	);
}

/** The refusals about the end, which the field shows. */
const endErrors = {
	"access.role_assignment.end_not_after_start": "validTo",
	"access.role_assignment.end_in_past": "validTo",
	"access.role_assignment.already_assigned": "validTo",
};

/** Gives a role assignment another end, later or earlier, or none. */
function ChangeEnd({ title, assignment, onClose, onDone }: OneAssignmentProps) {
	const change = useChangeAssignmentEnd(assignment.id);
	const summaryId = useId();
	const form = useForm({
		defaultValues: { validTo: assignment.validTo },
		canSubmitWhenInvalid: true,
		validators: {
			onSubmitAsync: async ({ value: { validTo } }) => {
				try {
					await change.mutateAsync(validTo, { onSuccess: onDone });
					return undefined;
				} catch (error) {
					return fieldErrors(error, endErrors);
				}
			},
		},
	});

	return (
		<Modal title={title} describedBy={summaryId} onClose={onClose}>
			<DialogForm
				onSubmit={form.handleSubmit}
				error={fieldErrors(change.error, endErrors) ? null : change.error}
				submitLabel={m.c_save()}
				onCancel={onClose}
			>
				<div id={summaryId}>
					<Summary assignment={assignment} />
				</div>
				<form.Field name="validTo" validators={{ onSubmit: instantSchema }}>
					{(field) => (
						<DateTimeField
							id="role-assignment-end"
							label={m.organization_ends()}
							hint={m.organization_endsHint()}
							error={firstCode(field.state.meta.errors)}
							value={field.state.value}
							onChange={field.handleChange}
						/>
					)}
				</form.Field>
			</DialogForm>
		</Modal>
	);
}

/** Ends a role assignment now, or withdraws one that hasn't started. The API refuses to take the last administrator away, and says so here. */
function Revoke({ title, assignment, onClose, onDone }: OneAssignmentProps) {
	const revoke = useRevokeAssignment(assignment.id);
	return (
		<ConfirmDialog
			title={title}
			text={
				assignment.state === "future"
					? m.roles_revokeFuture()
					: assignment.principal.type === "position"
						? m.roles_revokePosition()
						: m.roles_revokeUser()
			}
			submitLabel={m.roles_revoke()}
			onConfirm={() => revoke.mutateAsync(undefined, { onSuccess: onDone })}
			error={revoke.error}
			onClose={onClose}
		>
			<Summary assignment={assignment} />
		</ConfirmDialog>
	);
}
