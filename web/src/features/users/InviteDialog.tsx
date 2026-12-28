import { useForm } from "@tanstack/react-form";
import { useState } from "react";
import { fieldErrors, firstCode } from "#/api/form-errors";
import DialogForm from "#/components/DialogForm";
import Field from "#/components/Field";
import { selectClass } from "#/components/input";
import Modal from "#/components/Modal";
import type { PickerOption } from "#/components/Picker";
import TextField from "#/components/TextField";
import { PositionPicker } from "#/features/organization/PositionPicker";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { m } from "#/paraglide/messages";
import { useInviteUser } from "./changes";
import { emailSchema, personNameSchema } from "./schemas";

/** What the form holds. An empty language is the organization's: the user then follows it, whatever it becomes. */
type InviteValues = {
	email: string;
	firstName: string;
	lastName: string;
	language: string;
	position: PickerOption | null;
};

const nobody: InviteValues = {
	email: "",
	firstName: "",
	lastName: "",
	language: "",
	position: null,
};

const languages: Record<string, () => string> = {
	fr: m.users_languageFr,
	ht: m.users_languageHt,
	en: m.users_languageEn,
};

/** The refusals of the invitation, then of the position, that are about one field, not about the whole form. */
const inviteErrors = {
	"identity.user.email_taken": "email",
	"identity.invitation.language_not_enabled": "language",
};
const positionErrors = {
	"organization.position.not_found": "position",
	"organization.position.archived": "position",
	"organization.assignment.already_holder": "position",
	"authorization.permission_missing": "position",
};

type InviteDialogProps = {
	onClose: () => void;
	/** The invitation has gone out, to this user. */
	onDone: (userId: string) => void;
};

/**
 * Invites a user, with a position or not. When the invitation goes out and the position is refused, the dialog stays for the position alone:
 * sending the whole form again would only say that the address is taken.
 */
export default function InviteDialog({ onClose, onDone }: InviteDialogProps) {
	const invite = useInviteUser();
	const [invited, setInvited] = useState<{ id: string; name: string } | null>(
		null,
	);
	const [error, setError] = useState<Error | null>(null);
	const mayAssign = can(useSignedInUser(), permissions.assignmentsManage);
	/** Shows why it was refused, next to the field it's about or under them all. */
	const refuse = (
		reason: unknown,
		fieldOf: Readonly<Record<string, string>>,
	) => {
		const fields = fieldErrors(reason, fieldOf);
		setError(fields ? null : (reason as Error));
		return fields;
	};
	const form = useForm({
		defaultValues: nobody,
		canSubmitWhenInvalid: true,
		validators: {
			onSubmitAsync: async ({ value: { position, language, ...typed } }) => {
				if (invited !== null && position === null) {
					return { fields: { position: "validation.required" } };
				}
				const firstName = typed.firstName.trim();
				const lastName = typed.lastName.trim();
				setError(null);
				try {
					const { userId, refusal } = await invite.mutateAsync(
						{
							person: {
								email: typed.email.trim(),
								firstName,
								lastName,
								language: language || null,
							},
							positionId: position?.id ?? null,
							invitedId: invited?.id ?? null,
						},
						{
							// Not called for a dialog closed before the answer: both steps are then done, or not, without it.
							onSuccess: ({ userId, refusal }) => {
								if (userId !== null && refusal === null) onDone(userId);
							},
						},
					);
					if (refusal === null) return undefined;
					if (userId !== null) {
						setInvited({ id: userId, name: `${firstName} ${lastName}` });
					}
					return refuse(refusal, positionErrors);
				} catch (reason) {
					return refuse(reason, inviteErrors);
				}
			},
		},
	});
	const send = () => {
		// The form keeps what the API refused until its field changes, and sends nothing meanwhile: trying again as it is would do nothing.
		form.setErrorMap({ onSubmit: { fields: {} } });
		return form.handleSubmit();
	};
	const close = invited === null ? onClose : () => onDone(invited.id);

	return (
		<Modal title={m.users_invite()} onClose={close}>
			<DialogForm
				onSubmit={send}
				error={error}
				submitLabel={
					invited === null ? m.users_inviteSubmit() : m.users_givePosition()
				}
				cancelLabel={invited === null ? undefined : m.c_close()}
				onCancel={close}
			>
				{/* Always there, or a screen reader wouldn't read its first text. */}
				<div
					role="status"
					className={
						invited === null ? "sr-only" : "wrap-anywhere text-sm text-text-col"
					}
				>
					{invited && m.users_positionMissing({ name: invited.name })}
				</div>
				{invited === null && (
					<>
						<form.Field name="email" validators={{ onChange: emailSchema }}>
							{(field) => (
								<TextField
									id="invite-email"
									// Not type="email", whose value Chrome rewrites when the domain has an accent.
									inputMode="email"
									label={m.users_email()}
									error={firstCode(field.state.meta.errors)}
									name={field.name}
									value={field.state.value}
									onChange={(event) => field.handleChange(event.target.value)}
									onBlur={field.handleBlur}
									autoComplete="off"
									spellCheck={false}
								/>
							)}
						</form.Field>
						<div className="grid items-start gap-5 sm:grid-cols-2">
							<form.Field
								name="firstName"
								validators={{ onChange: personNameSchema }}
							>
								{(field) => (
									<TextField
										id="invite-first-name"
										label={m.users_firstName()}
										error={firstCode(field.state.meta.errors)}
										name={field.name}
										value={field.state.value}
										onChange={(event) => field.handleChange(event.target.value)}
										onBlur={field.handleBlur}
										autoComplete="off"
										spellCheck={false}
									/>
								)}
							</form.Field>
							<form.Field
								name="lastName"
								validators={{ onChange: personNameSchema }}
							>
								{(field) => (
									<TextField
										id="invite-last-name"
										label={m.users_lastName()}
										error={firstCode(field.state.meta.errors)}
										name={field.name}
										value={field.state.value}
										onChange={(event) => field.handleChange(event.target.value)}
										onBlur={field.handleBlur}
										autoComplete="off"
										spellCheck={false}
									/>
								)}
							</form.Field>
						</div>
						<form.Field name="language">
							{(field) => (
								<Field
									id="invite-language"
									label={m.users_language()}
									hint={m.users_languageHint()}
									error={firstCode(field.state.meta.errors)}
								>
									{(describedBy, invalid) => (
										<select
											id="invite-language"
											aria-describedby={describedBy}
											aria-invalid={invalid}
											value={field.state.value}
											onChange={(event) =>
												field.handleChange(event.target.value)
											}
											className={selectClass}
										>
											<option value="">{m.users_languageDefault()}</option>
											{Object.entries(languages).map(([language, name]) => (
												<option key={language} value={language}>
													{name()}
												</option>
											))}
										</select>
									)}
								</Field>
							)}
						</form.Field>
					</>
				)}
				{mayAssign && (
					<form.Field name="position">
						{(field) => (
							<PositionPicker
								id="invite-position"
								label={m.users_position()}
								hint={invited === null ? m.users_positionHint() : undefined}
								error={firstCode(field.state.meta.errors)}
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
