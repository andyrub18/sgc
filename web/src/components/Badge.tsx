import type { ReactNode } from "react";

const tones = {
	amber: "border-transparent bg-amber-light text-amber-text",
	red: "border-transparent bg-red-light text-red-text",
	neutral: "border-border bg-surf text-text-col",
};

type BadgeProps = {
	tone?: keyof typeof tones;
	children: ReactNode;
};

/** A short mark next to a name, such as "Vacant". It has its own background, so it reads on any other. */
export default function Badge({ tone = "neutral", children }: BadgeProps) {
	return (
		<span
			className={`inline-flex shrink-0 items-center whitespace-nowrap rounded-full border px-2.5 py-0.5 text-xs font-bold ${tones[tone]}`}
		>
			{children}
		</span>
	);
}
