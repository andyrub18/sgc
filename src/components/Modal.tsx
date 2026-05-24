import { X } from "lucide-react";
import type { ReactNode } from "react";
import { useEffect, useRef } from "react";
import type { OnClose } from "../types";

type ModalProps = {
	title: string;
	onClose: OnClose;
	children: ReactNode;
	width?: number;
	closeLabel?: string;
};

export default function Modal({
	title,
	onClose,
	children,
	width = 480,
	closeLabel = "Fermer",
}: ModalProps) {
	const panelRef = useRef<HTMLDivElement>(null);

	useEffect(() => {
		const previous = document.activeElement as HTMLElement | null;

		// Move initial focus into the panel
		const FOCUSABLE =
			'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';
		const first = panelRef.current?.querySelector<HTMLElement>(FOCUSABLE);
		first?.focus();

		function handleKeyDown(e: KeyboardEvent) {
			if (e.key === "Escape") {
				onClose();
				return;
			}
			if (e.key !== "Tab") return;

			const focusable = Array.from(
				panelRef.current?.querySelectorAll<HTMLElement>(FOCUSABLE) ?? [],
			);
			if (focusable.length === 0) return;

			const firstEl = focusable[0];
			const lastEl = focusable[focusable.length - 1];

			if (e.shiftKey) {
				if (document.activeElement === firstEl) {
					e.preventDefault();
					lastEl.focus();
				}
			} else {
				if (document.activeElement === lastEl) {
					e.preventDefault();
					firstEl.focus();
				}
			}
		}

		document.addEventListener("keydown", handleKeyDown);
		return () => {
			document.removeEventListener("keydown", handleKeyDown);
			previous?.focus();
		};
	}, [onClose]);

	return (
		<div className="fixed inset-0 z-50 flex items-center justify-center">
			<button
				type="button"
				aria-label={closeLabel}
				tabIndex={-1}
				className="absolute inset-0 bg-black/75 cursor-default"
				onClick={onClose}
			/>
			<div
				ref={panelRef}
				role="dialog"
				aria-modal="true"
				aria-labelledby="modal-title"
				style={{ width, maxWidth: "min(92vw, 100% - 2rem)", maxHeight: "88vh" }}
				className="relative bg-surf border border-border-col rounded-2xl flex flex-col shadow-xl mx-4 sm:mx-0"
			>
				<div className="flex items-center justify-between px-4 py-3 sm:px-5 sm:py-4 border-b border-border-col shrink-0">
					<span
						id="modal-title"
						className="font-extrabold text-sm text-text-col"
					>
						{title}
					</span>
					<button
						type="button"
						onClick={onClose}
						aria-label={closeLabel}
						className="text-muted flex p-0.5 hover:text-text-col"
					>
						<X size={17} />
					</button>
				</div>
				<div className="p-4 sm:p-5 overflow-y-auto">{children}</div>
			</div>
		</div>
	);
}
