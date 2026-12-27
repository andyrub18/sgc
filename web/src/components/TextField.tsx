import type { ComponentProps } from "react";
import Field, { type FieldProps } from "./Field";
import { inputClass } from "./input";

type TextFieldProps = FieldProps & Omit<ComponentProps<"input">, "className">;

/** A form's text field: a `Field` around an `<input>`, which takes the input's own properties. */
export default function TextField({
	id,
	label,
	hint,
	error,
	...input
}: TextFieldProps) {
	return (
		<Field id={id} label={label} hint={hint} error={error}>
			{(describedBy, invalid) => (
				<input
					{...input}
					id={id}
					aria-describedby={describedBy}
					aria-invalid={invalid}
					className={inputClass}
				/>
			)}
		</Field>
	);
}
