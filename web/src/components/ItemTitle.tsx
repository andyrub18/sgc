import { useCanGoBack } from "@tanstack/react-router";
import { type ReactNode, useEffect, useRef } from "react";

/**
 * The name of what a page is about, under the page's own title: a user, a role. It takes the focus when the page opens from SGC: the link
 * or the dialog that led there is gone, and the focus with it. A screen reader then reads the name.
 */
export function ItemTitle({ children }: { children: ReactNode }) {
	const title = useRef<HTMLHeadingElement>(null);
	const fromSgc = useCanGoBack();
	useEffect(() => {
		if (fromSgc && document.activeElement === document.body) {
			title.current?.focus({ preventScroll: true });
		}
	}, [fromSgc]);

	return (
		<h2
			ref={title}
			tabIndex={-1}
			className="min-w-0 wrap-anywhere text-xl font-black tracking-tight text-text-col outline-none"
		>
			{children}
		</h2>
	);
}
