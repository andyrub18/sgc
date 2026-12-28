import { useForm } from "@tanstack/react-form";
import { fieldErrors, firstCode } from "#/api/form-errors";
import DialogForm from "#/components/DialogForm";
import TextField from "#/components/TextField";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import type { useCreateUnit } from "./changes";
import type { OrgUnit, OrgUnitFields } from "./queries";
import { codeSchema, unitNameSchema, unitTypeSchema } from "./schemas";

type UnitFormProps = {
	initial: OrgUnitFields;
	/** Creates the unit, or changes it. */
	save: ReturnType<typeof useCreateUnit>;
	submitLabel: string;
	/** The org chart's units, whose types the type field suggests. */
	units: readonly OrgUnit[];
	onCancel: () => void;
	/** Shows the unit, once it's saved. */
	onSaved: (unitId: string) => void;
};

/** The refusal that is about the code, not about the whole form. */
const fieldOf = { "organization.unit.code_taken": "code" };

/** A unit's name, code and type. */
export function UnitForm({
	initial,
	save,
	submitLabel,
	units,
	onCancel,
	onSaved,
}: UnitFormProps) {
	const form = useForm({
		defaultValues: initial,
		// Or a field in error would keep the others from being checked, and from saying that they're missing.
		canSubmitWhenInvalid: true,
		validators: {
			onSubmitAsync: async ({ value: { code, name, type } }) => {
				try {
					await save.mutateAsync(
						{ code: code.trim(), name, type },
						// Not called for a dialog closed before the answer.
						{ onSuccess: ({ id }) => onSaved(id) },
					);
					return undefined;
				} catch (error) {
					return fieldErrors(error, fieldOf);
				}
			},
		},
	});
	const types = [...new Set(units.map(({ type }) => type))].sort(
		new Intl.Collator(getLocale()).compare,
	);

	return (
		<DialogForm
			onSubmit={form.handleSubmit}
			error={fieldErrors(save.error, fieldOf) ? null : save.error}
			submitLabel={submitLabel}
			onCancel={onCancel}
		>
			<form.Field name="name" validators={{ onChange: unitNameSchema }}>
				{(field) => (
					<TextField
						id="unit-name"
						label={m.organization_name()}
						error={firstCode(field.state.meta.errors)}
						name={field.name}
						value={field.state.value}
						onChange={(event) => field.handleChange(event.target.value)}
						onBlur={field.handleBlur}
						autoComplete="off"
					/>
				)}
			</form.Field>
			<form.Field name="code" validators={{ onChange: codeSchema }}>
				{(field) => (
					<TextField
						id="unit-code"
						label={m.organization_code()}
						hint={m.organization_codeHint()}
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
			<form.Field name="type" validators={{ onChange: unitTypeSchema }}>
				{(field) => (
					<TextField
						id="unit-type"
						label={m.organization_type()}
						hint={m.organization_typeHint()}
						error={firstCode(field.state.meta.errors)}
						name={field.name}
						value={field.state.value}
						onChange={(event) => field.handleChange(event.target.value)}
						onBlur={field.handleBlur}
						list="unit-types"
					/>
				)}
			</form.Field>
			<datalist id="unit-types">
				{types.map((type) => (
					<option key={type} value={type} />
				))}
			</datalist>
		</DialogForm>
	);
}
