import { useState } from "react";
import { localDay } from "#/lib/calendar";
import {
	incompleteDateTime,
	parseDay,
	parseTime,
	toInstant,
} from "#/lib/date-time-input";
import { dateOrder, formatDay, formatTime } from "#/lib/format";
import { formatLongDateTime } from "#/lib/long-date";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import DayInput from "./DayInput";
import Field, { type FieldProps } from "./Field";
import { inputClass } from "./input";

type DateTimeFieldProps = FieldProps & {
	/** The instant (ISO 8601, UTC), `null` for none, or `incompleteDateTime`. */
	value: string | null;
	/** Gets an instant, `null` once the field is empty, or `incompleteDateTime` while the date is half typed, which a form's schema refuses. */
	onChange: (value: string | null) => void;
};

/** What the two boxes say, and the value they gave. */
type Draft = { date: string; time: string; value: string | null };

/**
 * A date and time, in the user's time zone. The user types them as SGC's language writes them, or opens a calendar for the day.
 * Not the browser's own field: it follows the browser's language, so a French page would ask for the month before the day.
 * A day without a time starts at midnight, as a file's days do (`TimeZones.StartOfDay`). The date shows again below in words.
 */
export default function DateTimeField({
	value,
	onChange,
	...field
}: DateTimeFieldProps) {
	const locale = getLocale();
	const [draft, setDraft] = useState<Draft | null>(null);

	const instant = value === incompleteDateTime ? null : value;
	const written = {
		date: instant ? formatDay(localDay(new Date(instant)), locale) : "",
		time: instant ? formatTime(instant, locale) : "",
	};
	// What the user is typing stays as typed, until the form gives another value.
	const boxes = draft !== null && draft.value === value ? draft : written;
	const readbackId = `${field.id}-readback`;

	const read = (date: string, time: string): string | null => {
		if (date.trim() === "" && time.trim() === "") return null;
		const typedDay = parseDay(date, dateOrder(locale));
		const typedTime = time.trim() === "" ? "00:00" : parseTime(time);
		return typedDay === null || typedTime === null
			? incompleteDateTime
			: toInstant(typedDay, typedTime);
	};
	const type = (typed: { date?: string; time?: string }) => {
		const next = { ...boxes, ...typed };
		const nextValue = read(next.date, next.time);
		setDraft({ ...next, value: nextValue });
		if (nextValue !== value) onChange(nextValue);
	};

	return (
		<Field {...field}>
			{(describedBy, invalid) => (
				<div>
					<DayInput
						id={field.id}
						label={field.label}
						text={boxes.date}
						day={parseDay(boxes.date, dateOrder(locale))}
						onText={(date) => type({ date })}
						onLeave={() => {
							// "1/2/2027" and "8" become "01/02/2027" and "08:00". What isn't a date stays, to be corrected.
							if (value !== incompleteDateTime) setDraft(null);
						}}
						describedBy={
							[describedBy, instant && readbackId].filter(Boolean).join(" ") ||
							undefined
						}
						invalid={invalid}
					>
						<input
							value={boxes.time}
							onChange={(event) => type({ time: event.target.value })}
							placeholder={m.date_timeFormat()}
							autoComplete="off"
							aria-label={m.date_time({ label: field.label })}
							aria-describedby={describedBy}
							aria-invalid={invalid}
							className={`${inputClass} max-w-28 placeholder:text-muted`}
						/>
					</DayInput>
					{instant !== null && (
						<p id={readbackId} className="mt-1.5 text-xs text-muted">
							{formatLongDateTime(instant, locale)}
						</p>
					)}
				</div>
			)}
		</Field>
	);
}
