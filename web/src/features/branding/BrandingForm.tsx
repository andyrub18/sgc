import { useForm } from "@tanstack/react-form";
import type { ReactNode } from "react";
import { errorMessage, messageForCode } from "#/api/error-messages";
import { ApiError } from "#/api/errors";
import { isHexColor } from "#/lib/contrast";
import { m } from "#/paraglide/messages";
import type { Branding, useUpdateBranding } from "./queries";
import { accentColorSchema, displayNameSchema } from "./schemas";

type BrandingFormProps = {
	/** The stored branding. The page gives the form a new key when it changes, so the form starts again from it. */
	branding: Branding;
	/** The save, for a user who may change the branding. Without it, the form is read-only. */
	save?: ReturnType<typeof useUpdateBranding>;
};

// A field's errors are the schema's issues, whose messages are the API's codes, or the API's own codes after a save.
function firstCode(errors: readonly unknown[]): string | undefined {
	const [error] = errors;
	if (typeof error === "string") return error;
	if (typeof error === "object" && error !== null && "message" in error) {
		return String(error.message);
	}
	return undefined;
}

const inputClass =
	"min-h-11 w-full rounded-lg border border-border bg-surf px-3 text-sm text-text-col read-only:bg-surf2 read-only:text-muted aria-invalid:border-red-text focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-accent-text";

export function BrandingForm({ branding, save }: BrandingFormProps) {
	const readOnly = save === undefined;
	const form = useForm({
		defaultValues: {
			displayName: branding.displayName,
			accentColor: branding.accentColor,
		},
		validators: {
			// Runs once every field is valid. The API answers with a code per field when it refuses a value: they go next to the fields,
			// and stay until the field changes.
			onSubmitAsync: async ({ value }) => {
				if (save === undefined) return undefined;
				try {
					await save.mutateAsync(value);
					return undefined;
				} catch (error) {
					return error instanceof ApiError &&
						Object.keys(error.fieldErrors).length > 0
						? { fields: { ...error.fieldErrors } }
						: undefined;
				}
			},
		},
	});

	return (
		<form
			noValidate
			onSubmit={(event) => {
				event.preventDefault();
				void form.handleSubmit();
			}}
			className="mt-5 grid gap-5"
		>
			<form.Field
				name="displayName"
				validators={{ onChange: displayNameSchema }}
			>
				{(field) => (
					<FieldRow
						id="branding-displayName"
						label={m.settings_displayName()}
						hint={m.settings_displayNameHint()}
						error={firstCode(field.state.meta.errors)}
					>
						{(describedBy, invalid) => (
							<input
								id="branding-displayName"
								name={field.name}
								value={field.state.value}
								onChange={(event) => field.handleChange(event.target.value)}
								onBlur={field.handleBlur}
								readOnly={readOnly}
								aria-describedby={describedBy}
								aria-invalid={invalid}
								autoComplete="organization"
								className={inputClass}
							/>
						)}
					</FieldRow>
				)}
			</form.Field>

			<form.Field
				name="accentColor"
				validators={{ onChange: accentColorSchema }}
			>
				{(field) => (
					<FieldRow
						id="branding-accentColor"
						label={m.settings_accentColor()}
						hint={m.settings_accentColorHint()}
						error={firstCode(field.state.meta.errors)}
					>
						{(describedBy, invalid) => (
							<div className="flex gap-2">
								<input
									type="color"
									aria-label={m.settings_pickColor()}
									value={
										isHexColor(field.state.value)
											? field.state.value.toLowerCase()
											: "#000000"
									}
									onChange={(event) => field.handleChange(event.target.value)}
									disabled={readOnly}
									className="h-11 w-14 shrink-0 cursor-pointer rounded-lg border border-border bg-surf p-1 disabled:cursor-default focus-visible:outline-2 focus-visible:outline-offset-1 focus-visible:outline-accent-text"
								/>
								<input
									id="branding-accentColor"
									name={field.name}
									value={field.state.value}
									onChange={(event) => field.handleChange(event.target.value)}
									onBlur={field.handleBlur}
									readOnly={readOnly}
									aria-describedby={describedBy}
									aria-invalid={invalid}
									autoComplete="off"
									spellCheck={false}
									className={`${inputClass} font-mono`}
								/>
							</div>
						)}
					</FieldRow>
				)}
			</form.Field>

			{readOnly ? (
				<p className="text-sm text-muted">{m.settings_readOnly()}</p>
			) : (
				<div className="flex flex-wrap items-center gap-3">
					<form.Subscribe selector={(state) => state.isSubmitting}>
						{(isSubmitting) => (
							<button
								type="submit"
								disabled={isSubmitting}
								className="min-h-11 rounded-lg bg-accent px-5 text-sm font-bold text-on-accent cursor-pointer disabled:cursor-wait disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text"
							>
								{isSubmitting ? m.c_saving() : m.c_save()}
							</button>
						)}
					</form.Subscribe>
					{save.isSuccess && (
						<p role="status" className="text-sm font-semibold text-green-text">
							{m.settings_saved()}
						</p>
					)}
					{save.isError && (
						<p role="alert" className="basis-full text-sm text-red-text">
							{errorMessage(save.error)}
						</p>
					)}
				</div>
			)}
		</form>
	);
}

type FieldRowProps = {
	id: string;
	label: string;
	hint: string;
	/** The first error's code. */
	error: string | undefined;
	children: (describedBy: string, invalid: boolean) => ReactNode;
};

function FieldRow({ id, label, hint, error, children }: FieldRowProps) {
	const describedBy =
		error === undefined ? `${id}-hint` : `${id}-hint ${id}-error`;
	return (
		<div className="grid gap-1.5">
			<label htmlFor={id} className="text-sm font-bold text-text-col">
				{label}
			</label>
			<p id={`${id}-hint`} className="text-xs text-muted">
				{hint}
			</p>
			{children(describedBy, error !== undefined)}
			{error !== undefined && (
				<p id={`${id}-error`} className="text-xs font-semibold text-red-text">
					{messageForCode(error)}
				</p>
			)}
		</div>
	);
}
