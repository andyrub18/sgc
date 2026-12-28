import { Link } from "@tanstack/react-router";
import { ChevronLeft } from "lucide-react";
import type { ReactNode } from "react";

type BackLinkProps = { to: "/users" | "/roles"; children: ReactNode };

/** From a page about one thing, up to the list it's in. */
export function BackLink({ to, children }: BackLinkProps) {
	return (
		<Link
			to={to}
			className="-ms-1 mb-2 inline-flex min-h-11 items-center gap-1 rounded-lg pe-2 text-sm font-semibold text-accent-text hover:underline focus-visible:outline-2 focus-visible:outline-accent-text"
		>
			<ChevronLeft size={16} aria-hidden="true" />
			{children}
		</Link>
	);
}
