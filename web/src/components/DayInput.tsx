import { CalendarDays } from "lucide-react";
import { type ReactNode, useRef, useState } from "react";
import type { Day } from "#/lib/calendar";
import { formatDay } from "#/lib/format";
import { useLeave } from "#/lib/use-leave";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import Calendar from "./Calendar";
import { inputClass } from "./input";

type DayInputProps = {
	id: string;
	label: string;
	/** What the box says, which may be half a date. */
	text: string;
	/** The day it says, which the calendar opens on. */
	day: Day | null;
	/** Gets what the user types, or the day chosen in the calendar, written the same way. */
	onText: (text: string) => void;
	/** The focus left the box, the calendar and what's beside them. */
	onLeave: () => void;
	describedBy: string | undefined;
	invalid: boolean;
	/** What goes on the same line: the time's box. */
	children?: ReactNode;
};

/** The box a day is typed in, and the calendar its button opens: what `DateField` and `DateTimeField` share. */
export default function DayInput({
	id,
	label,
	text,
	day,
	onText,
	onLeave,
	describedBy,
	invalid,
	children,
}: DayInputProps) {
	const openerRef = useRef<HTMLButtonElement>(null);
	const [open, setOpen] = useState(false);
	const close = () => {
		setOpen(false);
		openerRef.current?.focus();
	};
	const handleBlur = useLeave(() => {
		setOpen(false);
		onLeave();
	});

	return (
		// biome-ignore lint/a11y/noStaticElementInteractions: nothing to operate here, it sees the focus leave, and Escape from the calendar.
		<div
			onBlur={handleBlur}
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
						id={id}
						value={text}
						onChange={(event) => onText(event.target.value)}
						placeholder={m.date_format()}
						inputMode="numeric"
						autoComplete="off"
						aria-describedby={describedBy}
						aria-invalid={invalid}
						className={`${inputClass} pe-12 placeholder:text-muted`}
					/>
					<button
						ref={openerRef}
						type="button"
						aria-label={m.date_open({ label })}
						aria-expanded={open}
						// Safari takes the focus away from the calendar instead of giving it to the button: the calendar would close, then open again.
						onMouseDown={(event) => event.preventDefault()}
						onClick={() => (open ? close() : setOpen(true))}
						className="absolute inset-y-0 end-0 flex w-11 cursor-pointer items-center justify-center rounded-lg text-muted hover:text-text-col"
					>
						<CalendarDays size={18} />
					</button>
				</div>
				{children}
			</div>
			{open && (
				// biome-ignore lint/a11y/noStaticElementInteractions: nothing to operate here, a press between the days leaves the focus where it is.
				<div
					onMouseDown={(event) => event.preventDefault()}
					className="mt-1 rounded-lg border border-border bg-surf p-1 shadow-lg sm:max-w-88"
				>
					<Calendar
						value={day}
						onChange={(chosen) => {
							onText(formatDay(chosen, getLocale()));
							close();
						}}
					/>
				</div>
			)}
		</div>
	);
}
