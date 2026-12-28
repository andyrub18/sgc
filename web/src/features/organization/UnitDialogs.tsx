import { useForm } from "@tanstack/react-form";
import { fieldErrors, firstCode } from "#/api/form-errors";
import ConfirmDialog from "#/components/ConfirmDialog";
import DialogForm from "#/components/DialogForm";
import Modal from "#/components/Modal";
import type { PickerOption } from "#/components/Picker";
import { m } from "#/paraglide/messages";
import { type DialogProps, destinations } from "./actions";
import {
	useArchiveUnit,
	useChangeUnit,
	useCreateUnit,
	useMoveUnit,
} from "./changes";
import { OrgUnitPicker, topLevelId } from "./OrgUnitPicker";
import type { OrgUnit } from "./queries";
import { UnitForm } from "./UnitForm";

type UnitDialogProps = DialogProps & { unit: OrgUnit };

export function CreateUnit({
	title,
	parent,
	tree,
	onClose,
	onDone,
}: DialogProps & { parent: OrgUnit | null }) {
	const create = useCreateUnit(parent?.id ?? null);
	return (
		<Modal title={title} onClose={onClose}>
			<UnitForm
				initial={{ code: "", name: "", type: "" }}
				save={create}
				submitLabel={m.c_add()}
				units={tree.items}
				onCancel={onClose}
				onSaved={(id) => onDone({ unit: id })}
			/>
		</Modal>
	);
}

export function EditUnit({
	title,
	unit,
	tree,
	onClose,
	onDone,
}: UnitDialogProps) {
	const change = useChangeUnit(unit.id);
	return (
		<Modal title={title} onClose={onClose}>
			<UnitForm
				initial={{ code: unit.code, name: unit.name, type: unit.type }}
				save={change}
				submitLabel={m.c_save()}
				units={tree.items}
				onCancel={onClose}
				onSaved={() => onDone()}
			/>
		</Modal>
	);
}

/** The refusals that are about the new parent, not about the unit. */
const parentErrors = {
	"organization.unit.parent_not_found": "parentId",
	"organization.unit.parent_archived": "parentId",
	"organization.unit.move_into_own_subtree": "parentId",
	"organization.unit.too_deep": "parentId",
};

export function MoveUnit({
	title,
	unit,
	tree,
	onClose,
	onDone,
}: UnitDialogProps) {
	const move = useMoveUnit(unit.id);
	const form = useForm({
		defaultValues: { parentId: null as PickerOption | null },
		canSubmitWhenInvalid: true,
		validators: {
			onSubmitAsync: async ({ value: { parentId: parent } }) => {
				if (parent === null) {
					return { fields: { parentId: "validation.required" } };
				}
				try {
					await move.mutateAsync(parent.id === topLevelId ? null : parent.id, {
						onSuccess: () => onDone(),
					});
					return undefined;
				} catch (error) {
					return fieldErrors(error, parentErrors);
				}
			},
		},
	});

	return (
		<Modal title={title} onClose={onClose}>
			<DialogForm
				onSubmit={form.handleSubmit}
				error={fieldErrors(move.error, parentErrors) ? null : move.error}
				submitLabel={m.organization_move()}
				onCancel={onClose}
			>
				<form.Field name="parentId">
					{(field) => (
						<OrgUnitPicker
							id="unit-parent"
							label={m.organization_moveTo()}
							hint={m.organization_moveToHint()}
							error={firstCode(field.state.meta.errors)}
							value={field.state.value}
							onChange={field.handleChange}
							destinations={destinations(unit, tree)}
						/>
					)}
				</form.Field>
			</DialogForm>
		</Modal>
	);
}

export function ArchiveUnit({ title, unit, onClose, onDone }: UnitDialogProps) {
	const archive = useArchiveUnit(unit.id);
	return (
		<ConfirmDialog
			title={title}
			text={m.organization_archiveFinal()}
			submitLabel={m.c_archive()}
			onConfirm={() =>
				archive.mutateAsync(undefined, {
					onSuccess: () => onDone({ unit: unit.parentId ?? undefined }),
				})
			}
			error={archive.error}
			onClose={onClose}
		/>
	);
}
