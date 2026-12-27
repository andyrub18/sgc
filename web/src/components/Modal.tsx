import { X } from "lucide-react";
import { type ReactNode, useId, useRef } from "react";
import { m } from "#/paraglide/messages";
import type { OnClose } from "#/types";
import Dialog from "./Dialog";

type ModalProps = {
	title: string;
	/** The id of the text a screen reader reads when the dialog opens, after its title: what a confirmation is about. */
	describedBy?: string;
	onClose: OnClose;
	children: ReactNode;
};

/** A dialog with a title bar. The focus starts on the first control of its content, or on its close button when it has none. */
export default function Modal({
	title,
	describedBy,
	onClose,
	children,
}: ModalProps) {
	const titleId = useId();
	const contentRef = useRef<HTMLDivElement>(null);

	return (
		<Dialog
			labelledBy={titleId}
			describedBy={describedBy}
			onClose={onClose}
			onBackdropClick={onClose}
			initialFocus={contentRef}
			className="mx-4 flex w-120 max-w-[min(92vw,100%_-_2rem)] flex-col rounded-2xl border border-border bg-surf shadow-xl sm:mx-0"
		>
			<div className="flex items-center justify-between px-4 py-3 sm:px-5 sm:py-4 border-b border-border shrink-0">
				<h2
					id={titleId}
					className="min-w-0 wrap-anywhere font-extrabold text-sm text-text-col"
				>
					{title}
				</h2>
				<button
					type="button"
					onClick={onClose}
					aria-label={m.c_close()}
					className="-my-2 -mr-2 flex h-11 w-11 shrink-0 cursor-pointer items-center justify-center rounded-lg text-muted hover:text-text-col"
				>
					<X size={17} />
				</button>
			</div>
			<div ref={contentRef} className="p-4 sm:p-5 overflow-y-auto">
				{children}
			</div>
		</Dialog>
	);
}
