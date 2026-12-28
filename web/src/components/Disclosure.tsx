import { ChevronRight } from "lucide-react";
import type { ReactNode } from "react";

type DisclosureProps = {
	summary: string;
	children: ReactNode;
};

/** What shows on demand only, such as a list of what is over: a line that opens it. */
export default function Disclosure({ summary, children }: DisclosureProps) {
	return (
		<details className="group">
			<summary className="flex min-h-11 w-fit cursor-pointer list-none items-center gap-1 rounded-lg text-sm font-bold text-text-col focus-visible:outline-2 focus-visible:outline-accent-text [&::-webkit-details-marker]:hidden">
				<ChevronRight
					size={16}
					aria-hidden="true"
					className="group-open:rotate-90"
				/>
				{summary}
			</summary>
			{children}
		</details>
	);
}
