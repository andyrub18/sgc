import { messageForCode } from "#/api/error-messages";

export type RadioOption<T extends string = string> = {
	value: T;
	label: string;
	/** What tells two of the same label apart. */
	detail?: string;
};

type RadioFieldProps<T extends string> = {
	/** The name that the group's buttons share, and no other group of the page. */
	name: string;
	label: string;
	hint?: string;
	/** The first error's code. */
	error?: string;
	options: readonly RadioOption<T>[];
	/** `null` until the user chooses, where no option goes without saying. */
	value: T | null;
	onChange: (value: T) => void;
};

/** A form's field to choose one of a few options, which all show. With many, or some that the browser doesn't have, use a `Picker`. */
export default function RadioField<T extends string>({
	name,
	label,
	hint,
	error,
	options,
	value,
	onChange,
}: RadioFieldProps<T>) {
	const describedBy = [
		hint !== undefined && `${name}-hint`,
		error !== undefined && `${name}-error`,
	].filter((text) => text !== false);
	return (
		// Not a `<fieldset>`: a group of radio buttons can be invalid, and a plain group can't.
		<div
			role="radiogroup"
			aria-labelledby={`${name}-label`}
			aria-describedby={describedBy.join(" ") || undefined}
			aria-invalid={error !== undefined}
			className="group min-w-0"
		>
			<p
				id={`${name}-label`}
				className="mb-1.5 text-sm font-bold text-text-col"
			>
				{label}
			</p>
			{hint !== undefined && (
				<p id={`${name}-hint`} className="mb-1.5 text-xs text-muted">
					{hint}
				</p>
			)}
			<div className="divide-y divide-border rounded-lg border border-border group-aria-invalid:border-red-text">
				{options.map((option) => (
					<label
						key={option.value}
						className="flex min-h-11 cursor-pointer items-center gap-3 px-3 py-2"
					>
						<input
							type="radio"
							name={name}
							value={option.value}
							checked={option.value === value}
							onChange={() => onChange(option.value)}
							className="size-4 shrink-0 cursor-pointer accent-accent-text focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text"
						/>
						<span className="grid min-w-0 wrap-anywhere text-sm text-text-col">
							{option.label}
							{option.detail !== undefined && (
								<span className="text-xs text-muted">{option.detail}</span>
							)}
						</span>
					</label>
				))}
			</div>
			{error !== undefined && (
				<p
					id={`${name}-error`}
					className="mt-1.5 text-xs font-semibold text-red-text"
				>
					{messageForCode(error)}
				</p>
			)}
		</div>
	);
}
