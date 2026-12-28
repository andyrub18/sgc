import type { ReactNode } from "react";

// A new step takes the place of the button that led to it: its title takes the focus, which a screen reader then reads, from the top of the page.
function show(title: HTMLHeadingElement | null) {
	if (title === null) return;
	title.focus({ preventScroll: true });
	const page = title.closest("main");
	if (page) page.scrollTop = 0;
}

type StepTitleProps = {
	/** Whether another step led to this one, not the page's own opening. */
	arriving?: boolean;
	children: ReactNode;
};

export function StepTitle({ arriving = true, children }: StepTitleProps) {
	return (
		<h2
			ref={arriving ? show : undefined}
			tabIndex={-1}
			className="text-lg font-black text-text-col outline-none"
		>
			{children}
		</h2>
	);
}
