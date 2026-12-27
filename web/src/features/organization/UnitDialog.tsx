import { useForm } from "@tanstack/react-form";
import { useId } from "react";
import { fieldErrors, firstCode } from "#/api/form-errors";
import DialogForm from "#/components/DialogForm";
import Modal from "#/components/Modal";
import type { PickerOption } from "#/components/Picker";
import { m } from "#/paraglide/messages";
import { OrgUnitPicker, topLevelId } from "./OrgUnitPicker";
import {
	type OrgUnit,
	type OrgUnitTree,
	useArchiveUnit,
	useChangeUnit,
	useCreateUnit,
	useMoveUnit,
} from "./queries";
import { UnitForm } from "./UnitForm";
import { actionTitle, destinations, type UnitAction } from "./unit-actions";

type DialogProps = {
	tree: OrgUnitTree;
	onClose: () => void;
	/** It's done: shows this unit, or the top of the chart with `null`. */
	onDone: (unitId: string | null) => void;
};

/** The dialog of an action on the org chart. It loads when it opens: its forms are too heavy for the page (`docs/UI.md`). */
export default function UnitDialog({
	action,
	...props
}: DialogProps & { action: UnitAction }) {
	const title = actionTitle(action);
	switch (action.kind) {
		case "create":
			return <CreateUnit title={title} parent={action.parent} {...props} />;
		case "edit":
			return <EditUnit title={title} unit={action.unit} {...props} />;
		case "move":
			return <MoveUnit title={title} unit={action.unit} {...props} />;
		case "archive":
			return <ArchiveUnit title={title} unit={action.unit} {...props} />;
	}
}

type UnitDialogProps = DialogProps & { title: string; unit: OrgUnit };

function CreateUnit({
	title,
	parent,
	tree,
	onClose,
	onDone,
}: Omit<UnitDialogProps, "unit"> & { parent: OrgUnit | null }) {
	const create = useCreateUnit(parent?.id ?? null);
	return (
		<Modal title={title} onClose={onClose}>
			<UnitForm
				initial={{ code: "", name: "", type: "" }}
				save={create}
				submitLabel={m.c_add()}
				units={tree.items}
				onCancel={onClose}
				onSaved={onDone}
			/>
		</Modal>
	);
}

function EditUnit({ title, unit, tree, onClose, onDone }: UnitDialogProps) {
	const change = useChangeUnit(unit.id);
	return (
		<Modal title={title} onClose={onClose}>
			<UnitForm
				initial={{ code: unit.code, name: unit.name, type: unit.type }}
				save={change}
				submitLabel={m.c_save()}
				units={tree.items}
				onCancel={onClose}
				onSaved={onDone}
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

function MoveUnit({ title, unit, tree, onClose, onDone }: UnitDialogProps) {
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
						onSuccess: () => onDone(unit.id),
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

function ArchiveUnit({ title, unit, onClose, onDone }: UnitDialogProps) {
	const archive = useArchiveUnit(unit.id);
	const textId = useId();
	return (
		<Modal title={title} describedBy={textId} onClose={onClose}>
			<DialogForm
				onSubmit={() =>
					archive
						.mutateAsync(undefined, { onSuccess: () => onDone(unit.parentId) })
						// The form shows it, from `archive.error`.
						.catch(() => undefined)
				}
				error={archive.error}
				submitLabel={m.c_archive()}
				danger
				onCancel={onClose}
			>
				<p id={textId} className="text-sm text-text-col">
					{m.organization_archiveFinal()}
				</p>
			</DialogForm>
		</Modal>
	);
}
