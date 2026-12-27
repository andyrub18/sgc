import type { ReactNode } from "react";
import { messageForCode } from "#/api/error-messages";

export type FieldProps = {
	/** The id of the field's control. */
	id: string;
	label: string;
	hint?: string;
	/** The first error's code. */
	error?: string;
};

/** A form's field: its label, its hint and its error around the control, which `children` renders and links to the two texts. */
export default function Field({
	id,
	label,
	hint,
	error,
	children,
}: FieldProps & {
	children: (describedBy: string | undefined, invalid: boolean) => ReactNode;
}) {
	const describedBy = [
		hint !== undefined && `${id}-hint`,
		error !== undefined && `${id}-error`,
	].filter((text) => text !== false);
	return (
		<div className="grid gap-1.5">
			<label htmlFor={id} className="text-sm font-bold text-text-col">
				{label}
			</label>
			{hint !== undefined && (
				<p id={`${id}-hint`} className="text-xs text-muted">
					{hint}
				</p>
			)}
			{children(describedBy.join(" ") || undefined, error !== undefined)}
			{error !== undefined && (
				<p id={`${id}-error`} className="text-xs font-semibold text-red-text">
					{messageForCode(error)}
				</p>
			)}
		</div>
	);
}
