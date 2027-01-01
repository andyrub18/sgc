import { useState } from "react";
import type { Day } from "#/lib/calendar";
import { parseDay } from "#/lib/date-time-input";
import { dateOrder, formatDay } from "#/lib/format";
import { formatLongDay } from "#/lib/long-date";
import { getLocale } from "#/paraglide/runtime";
import DayInput from "./DayInput";
import Field, { type FieldProps } from "./Field";

type DateFieldProps = FieldProps & {
	value: Day | null;
	/** Gets a day once it's typed whole or chosen, and `null` once the field is empty, or left with something that isn't a day. */
	onChange: (day: Day | null) => void;
};

/**
 * A day, without a time: typed as SGC's language writes it, or chosen in a calendar (`DateTimeField` has the reasons). For a list's filter, which applies
 * as the user goes: half a date changes nothing, and it shows why once the user leaves it. The value may change a moment after `onChange`, as an address does.
 */
export default function DateField({
	value,
	onChange,
	error,
	...field
}: DateFieldProps) {
	const locale = getLocale();
	/** What the box says while the user types: `null` for the value, written out. */
	const [typed, setTyped] = useState<string | null>(null);
	const [wrong, setWrong] = useState(false);
	// The day asked for last, here or by the value, and the one the value had at the last render.
	const [asked, setAsked] = useState(value);
	const [seen, setSeen] = useState(value);
	if (value !== seen) {
		setSeen(value);
		if (value !== asked) {
			setAsked(value);
			setTyped(null);
			setWrong(false);
		}
	}

	const ask = (day: Day | null) => {
		if (day === asked) return;
		setAsked(day);
		onChange(day);
	};
	const text = typed ?? (asked === null ? "" : formatDay(asked, locale));
	const day = parseDay(text, dateOrder(locale));
	const readbackId = `${field.id}-readback`;

	return (
		<Field {...field} error={wrong ? "validation.format" : error}>
			{(describedBy, invalid) => (
				<div>
					<DayInput
						id={field.id}
						label={field.label}
						text={text}
						day={day}
						onText={(next) => {
							setTyped(next);
							setWrong(false);
							const nextDay = parseDay(next, dateOrder(locale));
							if (nextDay !== null || next.trim() === "") ask(nextDay);
						}}
						onLeave={() => {
							if (day !== null || text.trim() === "") {
								// "1/2/2027" becomes "01/02/2027".
								setTyped(null);
								return;
							}
							// Stays, to be corrected, and no longer counts.
							setWrong(true);
							ask(null);
						}}
						describedBy={
							[describedBy, day && readbackId].filter(Boolean).join(" ") ||
							undefined
						}
						invalid={invalid}
					/>
					{day !== null && (
						<p id={readbackId} className="mt-1.5 text-xs text-muted">
							{formatLongDay(day)}
						</p>
					)}
				</div>
			)}
		</Field>
	);
}
