import { type ReactNode, useId } from "react";
import type { OnClose } from "#/types";
import DialogForm from "./DialogForm";
import Modal from "./Modal";

type ConfirmDialogProps = {
	title: string;
	/** What it does. */
	text: string;
	/** What it does it to, such as a list. A screen reader reads it with the text. */
	children?: ReactNode;
	/** The button that does it. */
	submitLabel: string;
	/** Whether it takes something away, which its button's color says: true by default. */
	danger?: boolean;
	onConfirm: () => Promise<unknown>;
	/** Why it was refused. */
	error: Error | null;
	onClose: OnClose;
};

/** The confirmation before something that can't be undone, or that weighs on someone. The focus starts on Cancel, so that Enter alone does nothing. */
export default function ConfirmDialog({
	title,
	text,
	children,
	submitLabel,
	danger = true,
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
				danger={danger}
				onCancel={onClose}
			>
				<div
					id={textId}
					className="grid gap-3 wrap-anywhere text-sm text-text-col"
				>
					<p>{text}</p>
					{children}
				</div>
			</DialogForm>
		</Modal>
	);
}
