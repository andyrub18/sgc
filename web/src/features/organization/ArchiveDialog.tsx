import { useId } from "react";
import DialogForm from "#/components/DialogForm";
import Modal from "#/components/Modal";
import { m } from "#/paraglide/messages";

type ArchiveDialogProps = {
	title: string;
	/** What it does, which can't be undone. */
	text: string;
	/** Archives the unit or the position. */
	archive: () => Promise<unknown>;
	/** Why it was refused. */
	error: Error | null;
	onClose: () => void;
};

/** The confirmation before a unit or a position is archived. */
export function ArchiveDialog({
	title,
	text,
	archive,
	error,
	onClose,
}: ArchiveDialogProps) {
	const textId = useId();
	return (
		<Modal title={title} describedBy={textId} onClose={onClose}>
			<DialogForm
				// The form shows the refusal, from `error`.
				onSubmit={() => archive().catch(() => undefined)}
				error={error}
				submitLabel={m.c_archive()}
				danger
				onCancel={onClose}
			>
				<p id={textId} className="text-sm text-text-col">
					{text}
				</p>
			</DialogForm>
		</Modal>
	);
}
