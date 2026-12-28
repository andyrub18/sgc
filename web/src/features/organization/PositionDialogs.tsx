import { useSuspenseQuery } from "@tanstack/react-query";
import { useState } from "react";
import ConfirmDialog from "#/components/ConfirmDialog";
import DialogForm from "#/components/DialogForm";
import Modal from "#/components/Modal";
import RadioField from "#/components/RadioField";
import { m } from "#/paraglide/messages";
import { type DialogProps, positionDestinations } from "./actions";
import {
	useArchivePosition,
	useChangePosition,
	useCreatePosition,
	useSetHead,
} from "./changes";
import { PositionForm } from "./PositionForm";
import { type OrgPosition, type OrgUnit, unitQuery } from "./queries";

type InUnitProps = DialogProps & { unit: OrgUnit };
type PositionDialogProps = DialogProps & { position: OrgPosition };

/** Adds a position to the unit that shows, then shows it. */
export function CreatePosition({ title, unit, onClose, onDone }: InUnitProps) {
	const create = useCreatePosition();
	return (
		<Modal title={title} onClose={onClose}>
			<PositionForm
				initial={{
					title: "",
					code: "",
					unitId: { id: unit.id, label: unit.name },
					reportsToId: null,
				}}
				save={create}
				submitLabel={m.c_add()}
				onCancel={onClose}
				onSaved={onDone}
			/>
		</Modal>
	);
}

export function EditPosition({
	title,
	position,
	tree,
	onClose,
	onDone,
}: PositionDialogProps) {
	const change = useChangePosition(position.id);
	const { unit, reportsTo } = position;
	return (
		<Modal title={title} onClose={onClose}>
			<PositionForm
				initial={{
					title: position.title,
					code: position.code,
					unitId: { id: unit.id, label: unit.name },
					reportsToId: reportsTo && {
						id: reportsTo.id,
						label: reportsTo.title,
					},
				}}
				save={change}
				submitLabel={m.c_save()}
				move={{
					destinations: positionDestinations(tree),
					hint: position.isHead
						? m.organization_positionHeadHint()
						: m.organization_positionUnitHint(),
				}}
				onCancel={onClose}
				// The page follows the position to its new unit by itself.
				onSaved={() => onDone()}
			/>
		</Modal>
	);
}

export function ArchivePosition({
	title,
	position,
	onClose,
	onDone,
}: PositionDialogProps) {
	const archive = useArchivePosition(position.id);
	return (
		<ConfirmDialog
			title={title}
			text={m.organization_positionArchiveFinal()}
			submitLabel={m.c_archive()}
			onConfirm={() =>
				archive.mutateAsync(undefined, {
					onSuccess: () => onDone({ unit: position.unit.id }),
				})
			}
			error={archive.error}
			onClose={onClose}
		/>
	);
}

/** The choice that isn't a position: no head. */
const noHead = "";

/** Chooses which of the unit's positions is its head, or none. The page has loaded them: the button that opens this shows next to them. */
export function ChooseHead({ title, unit, onClose, onDone }: InUnitProps) {
	const { data } = useSuspenseQuery(unitQuery(unit.id));
	const setHead = useSetHead(unit.id);
	const [positionId, setPositionId] = useState(data.head?.id ?? noHead);
	return (
		<Modal title={title} onClose={onClose}>
			<DialogForm
				onSubmit={() =>
					setHead
						.mutateAsync(positionId === noHead ? null : positionId, {
							onSuccess: () => onDone(),
						})
						// The form shows it, from `setHead.error`.
						.catch(() => undefined)
				}
				error={setHead.error}
				submitLabel={m.c_save()}
				onCancel={onClose}
			>
				<RadioField
					name="unit-head"
					label={m.organization_headPosition()}
					options={[
						...data.positions.map(({ id, title: label, code }) => ({
							value: id,
							label,
							detail: code,
						})),
						{ value: noHead, label: m.organization_none() },
					]}
					value={positionId}
					onChange={setPositionId}
				/>
			</DialogForm>
		</Modal>
	);
}
