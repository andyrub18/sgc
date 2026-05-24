import type { ReactNode } from "react";

type CardProps = {
	children: ReactNode;
	className?: string;
	onClick?: () => void;
};

export default function Card({ children, className = "", onClick }: CardProps) {
	const base = "bg-surf border border-border-col rounded-xl";

	if (onClick) {
		return (
			<button
				type="button"
				onClick={onClick}
				className={[base, "cursor-pointer", className].join(" ")}
			>
				{children}
			</button>
		);
	}

	return <div className={[base, className].join(" ")}>{children}</div>;
}
