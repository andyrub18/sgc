import { type FocusEvent, useEffect, useRef } from "react";

/**
 * The `onBlur` of a field that opens a list or a calendar in the page: calls `leave`, which closes it, when the focus goes elsewhere.
 * With the mouse, only once the click is over. Closing moves what comes after the field: at the press, the click would miss its button.
 */
export function useLeave(
	leave: () => void,
): (event: FocusEvent<HTMLElement>) => void {
	const pressed = useRef(false);
	useEffect(() => {
		const press = () => {
			pressed.current = true;
		};
		const release = () => {
			pressed.current = false;
		};
		document.addEventListener("mousedown", press, true);
		document.addEventListener("mouseup", release, true);
		return () => {
			document.removeEventListener("mousedown", press, true);
			document.removeEventListener("mouseup", release, true);
		};
	}, []);

	return ({ currentTarget: field, relatedTarget }) => {
		if (field.contains(relatedTarget)) return;
		if (!pressed.current) {
			leave();
			return;
		}
		const leaveAfterClick = () =>
			setTimeout(() => {
				// A click on the field's label gives it the focus back.
				if (!field.contains(document.activeElement)) leave();
			});
		document.addEventListener("mouseup", leaveAfterClick, { once: true });
	};
}
