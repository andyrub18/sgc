import { CalendarDays } from "lucide-react";
import { useRef, useState } from "react";
import { type Day, localDay } from "#/lib/calendar";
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
import Calendar from "./Calendar";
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
	const openerRef = useRef<HTMLButtonElement>(null);
	const [open, setOpen] = useState(false);
	const [draft, setDraft] = useState<Draft | null>(null);

	const instant = value === incompleteDateTime ? null : value;
	const written = {
		date: instant ? formatDay(localDay(new Date(instant)), locale) : "",
		time: instant ? formatTime(instant, locale) : "",
	};
	// What the user is typing stays as typed, until the form gives another value.
	const boxes = draft !== null && draft.value === value ? draft : written;
	const day = parseDay(boxes.date, dateOrder(locale));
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
	const choose = (chosen: Day) => {
		type({ date: formatDay(chosen, locale) });
		close();
	};
	const close = () => {
		setOpen(false);
		openerRef.current?.focus();
	};

	return (
		<Field {...field}>
			{(describedBy, invalid) => (
				// biome-ignore lint/a11y/noStaticElementInteractions: nothing to operate here, it sees the focus leave, and Escape from the calendar.
				<div
					onBlur={(event) => {
						if (event.currentTarget.contains(event.relatedTarget)) return;
						setOpen(false);
						// "1/2/2027" and "8" become "01/02/2027" and "08:00". What isn't a date stays, to be corrected.
						if (value !== incompleteDateTime) setDraft(null);
					}}
					onKeyDown={(event) => {
						if (event.key !== "Escape" || !open) return;
						// Closes the calendar only, not the dialog the field is in.
						event.preventDefault();
						close();
					}}
				>
					<div className="flex flex-wrap gap-2">
						<div className="relative flex-1 basis-44">
							<input
								id={field.id}
								value={boxes.date}
								onChange={(event) => type({ date: event.target.value })}
								placeholder={m.date_format()}
								inputMode="numeric"
								autoComplete="off"
								aria-describedby={
									[describedBy, instant && readbackId]
										.filter(Boolean)
										.join(" ") || undefined
								}
								aria-invalid={invalid}
								className={`${inputClass} pe-12 placeholder:text-muted`}
							/>
							<button
								ref={openerRef}
								type="button"
								aria-label={m.date_open({ label: field.label })}
								aria-expanded={open}
								// Safari takes the focus away from the calendar instead of giving it to the button: the calendar would close, then open again.
								onMouseDown={(event) => event.preventDefault()}
								onClick={() => (open ? close() : setOpen(true))}
								className="absolute inset-y-0 end-0 flex w-11 cursor-pointer items-center justify-center rounded-lg text-muted hover:text-text-col"
							>
								<CalendarDays size={18} />
							</button>
						</div>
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
					</div>
					{open && (
						// biome-ignore lint/a11y/noStaticElementInteractions: nothing to operate here, a press between the days leaves the focus where it is.
						<div
							onMouseDown={(event) => event.preventDefault()}
							className="mt-1 rounded-lg border border-border bg-surf p-1 shadow-lg sm:max-w-88"
						>
							<Calendar value={day} onChange={choose} />
						</div>
					)}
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
