import { useForm } from "@tanstack/react-form";
import { fieldErrors, firstCode } from "#/api/form-errors";
import DialogForm from "#/components/DialogForm";
import type { PickerOption } from "#/components/Picker";
import TextField from "#/components/TextField";
import { m } from "#/paraglide/messages";
import type { Destinations } from "./actions";
import { OrgUnitPicker } from "./OrgUnitPicker";
import { PositionPicker } from "./PositionPicker";
import type { useCreatePosition } from "./queries";
import { codeSchema, positionTitleSchema } from "./schemas";

type PositionValues = {
	title: string;
	code: string;
	unitId: PickerOption | null;
	reportsToId: PickerOption | null;
};

type PositionFormProps = {
	initial: PositionValues;
	/** Creates the position, or changes it. */
	save: ReturnType<typeof useCreatePosition>;
	submitLabel: string;
	/** Where the position can move, and what to know about it. A new one has none: it goes in the unit that shows. */
	move?: { destinations: Destinations; hint: string };
	onCancel: () => void;
	/** Shows the position, once it's saved. */
	onSaved: (place: { unit: string; position: string }) => void;
};

/** The refusals that are about one field, not about the whole form. */
const fieldOf = {
	"organization.position.code_taken": "code",
	"organization.position.reports_to_not_found": "reportsToId",
	"organization.position.reports_to_archived": "reportsToId",
	"organization.position.reporting_cycle": "reportsToId",
};
const fieldOfMove = {
	...fieldOf,
	"organization.unit.not_found": "unitId",
	"organization.position.unit_archived": "unitId",
};

/** A position's title, code, unit and the position it reports to. */
export function PositionForm({
	initial,
	save,
	submitLabel,
	move,
	onCancel,
	onSaved,
}: PositionFormProps) {
	const fields = move ? fieldOfMove : fieldOf;
	const form = useForm({
		defaultValues: initial,
		canSubmitWhenInvalid: true,
		validators: {
			onSubmitAsync: async ({
				value: { title, code, unitId: unit, reportsToId: reportsTo },
			}) => {
				// Its field has said that it's missing.
				if (unit === null) return undefined;
				try {
					await save.mutateAsync(
						{
							title,
							code: code.trim(),
							unitId: unit.id,
							reportsToId: reportsTo?.id ?? null,
						},
						{
							onSuccess: ({ id, unitId }) =>
								onSaved({ unit: unitId, position: id }),
						},
					);
					return undefined;
				} catch (error) {
					return fieldErrors(error, fields);
				}
			},
		},
	});

	return (
		<DialogForm
			onSubmit={form.handleSubmit}
			error={fieldErrors(save.error, fields) ? null : save.error}
			submitLabel={submitLabel}
			onCancel={onCancel}
		>
			<form.Field name="title" validators={{ onChange: positionTitleSchema }}>
				{(field) => (
					<TextField
						id="position-title"
						label={m.organization_positionTitle()}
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
						id="position-code"
						label={m.organization_code()}
						hint={m.organization_positionCodeHint()}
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
			{move && (
				<form.Field
					name="unitId"
					validators={{
						// Not while the user empties the field to look for another unit.
						onSubmit: ({ value }) =>
							value === null ? "validation.required" : undefined,
					}}
				>
					{(field) => (
						<OrgUnitPicker
							id="position-unit"
							label={m.organization_unit()}
							hint={move.hint}
							error={firstCode(field.state.meta.errors)}
							value={field.state.value}
							onChange={field.handleChange}
							destinations={move.destinations}
						/>
					)}
				</form.Field>
			)}
			<form.Field name="reportsToId">
				{(field) => (
					<PositionPicker
						id="position-reports-to"
						label={m.organization_reportsTo()}
						hint={m.organization_reportsToHint()}
						error={firstCode(field.state.meta.errors)}
						value={field.state.value}
						onChange={field.handleChange}
					/>
				)}
			</form.Field>
		</DialogForm>
	);
}
