import type { ButtonHTMLAttributes, ReactNode } from "react";
import type { ButtonVariant } from "../types";

const VARIANTS = {
	primary: "bg-accent text-white border-transparent",
	outline: "bg-transparent text-text-col border border-border-col",
	ghost: "bg-transparent text-muted border-transparent",
	danger: "bg-red-light text-red-text border-transparent",
	success: "bg-green-light text-green-text border-transparent",
	amber: "bg-amber-light text-amber-text border-transparent",
};

type ButtonProps = ButtonHTMLAttributes<HTMLButtonElement> & {
	v?: ButtonVariant;
	sm?: boolean;
	icon?: ReactNode;
};

export default function Button({
	children,
	v = "primary",
	onClick,
	sm,
	icon,
	disabled,
	className = "",
	...rest
}: ButtonProps) {
	return (
		<button
			onClick={onClick}
			disabled={disabled}
			className={[
				"inline-flex items-center gap-1 rounded-lg font-semibold cursor-pointer border",
				sm ? "px-2.5 py-1 text-xs" : "px-3.5 py-2 text-[13px]",
				VARIANTS[v] || VARIANTS.primary,
				disabled ? "opacity-50 cursor-not-allowed" : "",
				className,
			].join(" ")}
			{...rest}
		>
			{icon}
			{children}
		</button>
	);
}
