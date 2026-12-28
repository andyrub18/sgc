import { useId } from "react";
import type { OnClose } from "#/types";
import DialogForm from "./DialogForm";
import Modal from "./Modal";

type ConfirmDialogProps = {
	title: string;
	/** What it does. */
	text: string;
	/** The button that does it. */
	submitLabel: string;
	onConfirm: () => Promise<unknown>;
	/** Why it was refused. */
	error: Error | null;
	onClose: OnClose;
};

/** The confirmation before something that can't be undone. The focus starts on Cancel, so that Enter alone does nothing. */
export default function ConfirmDialog({
	title,
	text,
	submitLabel,
	onConfirm,
	error,
	onClose,
}: ConfirmDialogProps) {
	const textId = useId();
	return (
		<Modal title={title} describedBy={textId} onClose={onClose}>
			<DialogForm
				// The form shows the refusal, from `error`.
				onSubmit={() => onConfirm().catch(() => undefined)}
				error={error}
				submitLabel={submitLabel}
				danger
				onCancel={onClose}
			>
				<p id={textId} className="wrap-anywhere text-sm text-text-col">
					{text}
				</p>
			</DialogForm>
		</Modal>
	);
}
