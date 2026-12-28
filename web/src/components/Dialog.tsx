import {
	type ReactNode,
	type RefObject,
	useEffect,
	useEffectEvent,
	useRef,
} from "react";
import type { OnClose } from "#/types";

type DialogProps = {
	/** The id of the element that names the dialog: its title. */
	labelledBy: string;
	/** The id of the text a screen reader reads when the dialog opens, after its name. */
	describedBy?: string;
	/** Escape closes the dialog. */
	onClose: OnClose;
	/** What a click outside does: nothing by default. */
	onBackdropClick?: () => void;
	/** Where the focus starts: this element, or the first control in it. By default, the dialog's first control. */
	initialFocus?: RefObject<HTMLElement | null>;
	backdropClassName?: string;
	className: string;
	children: ReactNode;
};

const FOCUSABLE =
	'button:not([disabled]), [href], input:not([disabled], [type="hidden"]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';

const isRadio = (control: HTMLElement): control is HTMLInputElement =>
	control instanceof HTMLInputElement && control.type === "radio";

/** The controls that Tab reaches, in order. In a group where it reaches one, that's a calendar's current day, or the radio button chosen. */
function tabStops(container: HTMLElement): HTMLElement[] {
	const controls = [
		...container.querySelectorAll<HTMLElement>(FOCUSABLE),
	].filter((control) => control.tabIndex >= 0);
	const radios = controls.filter(isRadio);
	const chosen = new Set(
		radios.filter(({ checked }) => checked).map(({ name }) => name),
	);
	return controls.filter(
		(control) =>
			!isRadio(control) || control.checked || !chosen.has(control.name),
	);
}

// The open dialogs, the last one on top. Only that one answers the keyboard: a confirmation opened from a dialog closes alone.
const openDialogs: HTMLElement[] = [];

/**
 * The frame of every modal dialog: over the page, with the focus kept inside until it closes, then given back
 * (WCAG 2.2, 2.1.2 and 2.4.3). `Modal` adds a title bar to it.
 */
export default function Dialog({
	labelledBy,
	describedBy,
	onClose,
	onBackdropClick,
	initialFocus,
	backdropClassName = "bg-black/75",
	className,
	children,
}: DialogProps) {
	const panelRef = useRef<HTMLDivElement>(null);

	// Events of the effect below, which so runs only when the dialog opens and closes. If it ran again when the parent
	// renders with a new `onClose`, the focus would leave the field the user is typing in.
	const handleKeyDown = useEffectEvent((event: KeyboardEvent) => {
		const panel = panelRef.current;
		if (!panel || openDialogs.at(-1) !== panel) return;
		if (event.key === "Escape") {
			// A control that closed its own list, such as a picker, has prevented the default.
			if (!event.defaultPrevented) onClose();
			return;
		}
		// Enter, held on the button that opened the dialog, mustn't answer it too.
		if (event.key === "Enter" && event.repeat) event.preventDefault();
		if (event.key !== "Tab") return;

		const controls = tabStops(panel);
		const current = controls.indexOf(document.activeElement as HTMLElement);
		const end = event.shiftKey ? 0 : controls.length - 1;
		// The browser moves between the dialog's controls. Past the last one, or when none has the focus, it would leave the dialog.
		if (current === -1 || current === end) {
			event.preventDefault();
			(controls.at(event.shiftKey ? -1 : 0) ?? panel).focus();
		}
	});
	const takeFocus = useEffectEvent((panel: HTMLElement) => {
		const start = initialFocus?.current ?? panel;
		const target = start.matches(FOCUSABLE)
			? start
			: (tabStops(start)[0] ?? tabStops(panel)[0] ?? panel);
		target.focus();
	});

	useEffect(() => {
		const panel = panelRef.current;
		if (!panel) return;
		const previous = document.activeElement as HTMLElement | null;
		const onKeyDown = (event: KeyboardEvent) => handleKeyDown(event);

		openDialogs.push(panel);
		takeFocus(panel);
		document.addEventListener("keydown", onKeyDown);
		return () => {
			document.removeEventListener("keydown", onKeyDown);
			openDialogs.splice(openDialogs.indexOf(panel), 1);
			previous?.focus();
		};
	}, []);

	return (
		<div className="fixed inset-0 z-50 flex items-center justify-center">
			{/* For the mouse only: the keyboard has Escape, and screen readers the dialog's own buttons. */}
			<div
				aria-hidden="true"
				onClick={onBackdropClick}
				className={`absolute inset-0 ${backdropClassName}`}
			/>
			<div
				ref={panelRef}
				role="dialog"
				aria-modal="true"
				aria-labelledby={labelledBy}
				aria-describedby={describedBy}
				tabIndex={-1}
				className={`relative max-h-[88vh] ${className}`}
			>
				{children}
			</div>
		</div>
	);
}
