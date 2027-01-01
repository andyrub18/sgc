import type { ReactNode } from "react";

type CheckboxFieldProps = {
	checked: boolean;
	onChange: (checked: boolean) => void;
	/** Its label. */
	children: ReactNode;
};

/** A form's field to agree to one thing, or not. */
export default function CheckboxField({
	checked,
	onChange,
	children,
}: CheckboxFieldProps) {
	return (
		<label className="flex min-h-11 cursor-pointer items-center gap-3 text-sm text-text-col">
			<input
				type="checkbox"
				checked={checked}
				onChange={(event) => onChange(event.target.checked)}
				className="size-4 shrink-0 cursor-pointer accent-accent-text focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text"
			/>
			<span className="min-w-0 wrap-anywhere">{children}</span>
		</label>
	);
}
