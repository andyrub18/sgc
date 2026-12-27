import { ChevronLeft, ChevronRight } from "lucide-react";
import {
	type KeyboardEvent,
	useEffect,
	useEffectEvent,
	useId,
	useRef,
	useState,
} from "react";
import { flushSync } from "react-dom";
import {
	addDays,
	addMonths,
	type Day,
	dateOf,
	monthWeeks,
	today,
	weekdayOf,
} from "#/lib/calendar";
import { formatLongDay, formatMonth, weekdays } from "#/lib/long-date";
import { m } from "#/paraglide/messages";

type CalendarProps = {
	/** The chosen day, which the calendar opens on; today when there is none. */
	value: Day | null;
	onChange: (day: Day) => void;
};

const monthButton =
	"flex h-11 w-11 cursor-pointer items-center justify-center rounded-lg text-muted hover:bg-surf2 hover:text-text-col";

/**
 * A month to choose a day in (WAI-ARIA's date grid), which takes the focus when it shows. The arrows move by a day or a week, Home and End
 * to the ends of the week, Page Up and Page Down by a month, or by a year with Shift. Enter chooses.
 */
export default function Calendar({ value, onChange }: CalendarProps) {
	const titleId = useId();
	const gridRef = useRef<HTMLTableElement>(null);
	// The day that Tab reaches, whose month shows.
	const [current, setCurrent] = useState(value ?? today());
	const now = today();

	const focusCurrent = (options?: FocusOptions) =>
		gridRef.current
			?.querySelector<HTMLElement>('[tabindex="0"]')
			?.focus(options);
	const start = useEffectEvent(() => {
		focusCurrent({ preventScroll: true });
		// The whole month, which may open below a dialog's fold.
		gridRef.current?.parentElement?.scrollIntoView({ block: "nearest" });
	});
	useEffect(() => start(), []);

	const showMonth = (button: HTMLElement, count: number) => {
		// The focus may be on a day, which goes away with its month. Safari doesn't focus a button that's clicked.
		button.focus();
		setCurrent(addMonths(current, count));
	};

	const handleKeyDown = (event: KeyboardEvent) => {
		if (event.altKey || event.ctrlKey || event.metaKey) return;
		const months = event.shiftKey ? 12 : 1;
		const moves: Record<string, () => Day> = {
			ArrowLeft: () => addDays(current, -1),
			ArrowRight: () => addDays(current, 1),
			ArrowUp: () => addDays(current, -7),
			ArrowDown: () => addDays(current, 7),
			Home: () => addDays(current, 1 - weekdayOf(current)),
			End: () => addDays(current, 7 - weekdayOf(current)),
			PageUp: () => addMonths(current, -months),
			PageDown: () => addMonths(current, months),
		};
		const move = moves[event.key];
		if (move === undefined) return;
		event.preventDefault();
		// The day may be in a month that doesn't show yet.
		flushSync(() => setCurrent(move()));
		focusCurrent();
	};

	return (
		<div>
			<div className="flex items-center justify-between">
				<button
					type="button"
					aria-label={m.date_prevMonth()}
					onClick={(event) => showMonth(event.currentTarget, -1)}
					className={monthButton}
				>
					<ChevronLeft size={18} />
				</button>
				<p
					id={titleId}
					aria-live="polite"
					className="text-sm font-bold text-text-col"
				>
					{formatMonth(current)}
				</p>
				<button
					type="button"
					aria-label={m.date_nextMonth()}
					onClick={(event) => showMonth(event.currentTarget, 1)}
					className={monthButton}
				>
					<ChevronRight size={18} />
				</button>
			</div>
			<table
				ref={gridRef}
				// biome-ignore lint/a11y/noNoninteractiveElementToInteractiveRole: WAI-ARIA's own date grid is a table, which gives each day its weekday.
				role="grid"
				aria-labelledby={titleId}
				onKeyDown={handleKeyDown}
				className="w-full table-fixed text-center text-sm"
			>
				<thead>
					<tr>
						{weekdays.map((weekday) => (
							<th
								key={weekday()}
								scope="col"
								className="py-1 text-xs font-semibold text-muted"
							>
								<span aria-hidden="true">{weekday().slice(0, 3)}</span>
								<span className="sr-only">{weekday()}</span>
							</th>
						))}
					</tr>
				</thead>
				<tbody>
					{monthWeeks(current).map((week) => (
						<tr key={week.find((day) => day !== null)}>
							{week.map((day, index) =>
								day === null ? (
									<td key={weekdays[index]()} />
								) : (
									// biome-ignore lint/a11y/useAriaPropsSupportedByRole: a cell of a grid can be selected.
									<td key={day} aria-selected={day === value}>
										<button
											type="button"
											tabIndex={day === current ? 0 : -1}
											aria-label={formatLongDay(day)}
											aria-current={day === now ? "date" : undefined}
											onClick={() => onChange(day)}
											className={`h-11 w-full cursor-pointer rounded-lg ${
												day === value
													? "bg-accent font-bold text-on-accent"
													: `text-text-col hover:bg-surf2 ${day === now ? "font-bold underline underline-offset-4" : ""}`
											}`}
										>
											{dateOf(day)}
										</button>
									</td>
								),
							)}
						</tr>
					))}
				</tbody>
			</table>
		</div>
	);
}
