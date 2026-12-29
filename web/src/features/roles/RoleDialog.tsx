import { useForm } from "@tanstack/react-form";
import { useState } from "react";
import { fieldErrors, firstCode } from "#/api/form-errors";
import DialogForm from "#/components/DialogForm";
import Modal from "#/components/Modal";
import TextField from "#/components/TextField";
import { m } from "#/paraglide/messages";
import { useChangeRole, useCreateRole } from "./changes";
import { PermissionField } from "./PermissionField";
import type { Role } from "./queries";
import { roleDescriptionSchema, roleNameSchema } from "./schemas";

type DialogProps = {
	title: string;
	onClose: () => void;
	/** The role is saved. */
	onDone: (roleId: string) => void;
};

export type RoleDialogProps = DialogProps & {
	/**
	 * The role to change, as it was when the dialog opened, or `null` to create one. It stays that one while the dialog is open: the API compares
	 * its version with the role's, and would otherwise let a second click undo what someone else has just saved.
	 */
	initial: Role | null;
};

/** Creates or changes a role. */
export default function RoleDialog({ initial, ...props }: RoleDialogProps) {
	return initial === null ? (
		<CreateRole {...props} />
	) : (
		<ChangeRole initial={initial} {...props} />
	);
}

function CreateRole(props: DialogProps) {
	return (
		<RoleForm
			{...props}
			initial={null}
			save={useCreateRole()}
			submitLabel={m.roles_createSubmit()}
		/>
	);
}

function ChangeRole({ initial, ...props }: DialogProps & { initial: Role }) {
	return (
		<RoleForm
			{...props}
			initial={initial}
			save={useChangeRole(initial)}
			submitLabel={m.c_save()}
		/>
	);
}

type RoleFormProps = RoleDialogProps & {
	save: ReturnType<typeof useCreateRole>;
	submitLabel: string;
};

/** The refusal that is about the name, not about the whole form. */
const fieldOf = { "access.role.name_taken": "name" };
/** The fields that show their own refusal. */
const shownFields = ["name", "description"];

function RoleForm({
	title,
	initial,
	save,
	submitLabel,
	onClose,
	onDone,
}: RoleFormProps) {
	const [error, setError] = useState<Error | null>(null);
	const form = useForm({
		defaultValues: {
			name: initial?.name ?? "",
			description: initial?.description ?? "",
			permissions: initial?.permissions ?? [],
		},
		canSubmitWhenInvalid: true,
		validators: {
			onSubmitAsync: async ({ value }) => {
				setError(null);
				try {
					await save.mutateAsync(
						{
							name: value.name.trim(),
							description: value.description.trim(),
							permissions: value.permissions,
						},
						// Not called for a dialog closed before the answer.
						{ onSuccess: ({ id }) => onDone(id) },
					);
					return undefined;
				} catch (reason) {
					const refused = fieldErrors(reason, fieldOf);
					if (
						refused &&
						Object.keys(refused.fields).every((name) =>
							shownFields.includes(name),
						)
					) {
						return refused;
					}
					setError(reason as Error);
					return undefined;
				}
			},
		},
	});
	return (
		<Modal title={title} onClose={onClose}>
			<DialogForm
				onSubmit={form.handleSubmit}
				error={error}
				submitLabel={submitLabel}
				onCancel={onClose}
			>
				<form.Field name="name" validators={{ onChange: roleNameSchema }}>
					{(field) => (
						<TextField
							id="role-name"
							label={m.roles_name()}
							error={firstCode(field.state.meta.errors)}
							name={field.name}
							value={field.state.value}
							onChange={(event) => field.handleChange(event.target.value)}
							onBlur={field.handleBlur}
							autoComplete="off"
						/>
					)}
				</form.Field>
				<form.Field
					name="description"
					validators={{ onChange: roleDescriptionSchema }}
				>
					{(field) => (
						<TextField
							id="role-description"
							label={m.roles_description()}
							hint={m.roles_descriptionHint()}
							error={firstCode(field.state.meta.errors)}
							name={field.name}
							value={field.state.value}
							onChange={(event) => field.handleChange(event.target.value)}
							onBlur={field.handleBlur}
							autoComplete="off"
						/>
					)}
				</form.Field>
				{initial?.isBuiltIn ? (
					<p className="text-sm text-text-col">{m.roles_builtInNote()}</p>
				) : (
					<form.Field name="permissions">
						{(field) => (
							<PermissionField
								value={field.state.value}
								onChange={field.handleChange}
							/>
						)}
					</form.Field>
				)}
			</DialogForm>
		</Modal>
	);
}
