import {
	keepPreviousData,
	type QueryKey,
	type UseQueryOptions,
	useQuery,
} from "@tanstack/react-query";
import { X } from "lucide-react";
import { type KeyboardEvent, useEffect, useRef, useState } from "react";
import { errorMessage } from "#/api/error-messages";
import { formatNumber } from "#/lib/format";
import { searchText } from "#/lib/text-search";
import { useDebounced } from "#/lib/use-debounced";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import Field, { type FieldProps } from "./Field";
import { inputClass } from "./input";

/** Something to choose. Once chosen, the field shows its `label`; `detail` tells two of the same label apart. */
export type PickerOption = { id: string; label: string; detail?: string };

/** What a search found. `more`: there are others, which a longer text would find. */
export type PickerOptions = { options: PickerOption[]; more: boolean };

/** What each kind of picker takes: `UserPicker`, `PositionPicker`, `OrgUnitPicker`. */
export type PickerFieldProps = FieldProps & {
	value: PickerOption | null;
	onChange: (value: PickerOption | null) => void;
};

type PickerProps<TData, TKey extends QueryKey> = PickerFieldProps & {
	placeholder: string;
	/** The shortest text the search takes: 0 lists the first options before the user types. */
	minLength: number;
	/** The query that searches for a text. */
	query: (text: string) => UseQueryOptions<TData, Error, TData, TKey>;
	/** The options its answer holds for the text. */
	toOptions: (data: TData, text: string) => PickerOptions;
};

/** How long the user stops typing before the search starts, in milliseconds. */
const typingPause = 250;

/**
 * A field to choose one thing by typing a part of its name (WAI-ARIA's combobox with a list). The arrows go through the list, Enter chooses
 * and Escape closes it. Nothing is chosen until the user does: leaving the field brings back the last choice's name.
 * The list takes its place in the page, under the field, so that a dialog that scrolls doesn't cut it off.
 */
export default function Picker<TData, TKey extends QueryKey>({
	value,
	onChange,
	placeholder,
	minLength,
	query,
	toOptions,
	...field
}: PickerProps<TData, TKey>) {
	const inputRef = useRef<HTMLInputElement>(null);
	const popupRef = useRef<HTMLDivElement>(null);
	const [open, setOpen] = useState(false);
	// What the user is typing, or null when the field shows the choice's name.
	const [typed, setTyped] = useState<string | null>(null);
	const [activeId, setActiveId] = useState<string | null>(null);

	// What to look for, and what the query looks for: the same, a moment later.
	const wanted = searchText(typed ?? "");
	const text = useDebounced(wanted, typingPause);
	const tooShort = wanted.length < minLength;
	const found = useQuery({
		...query(text),
		select: (data) => toOptions(data, text),
		// Not while the user types, nor for the empty text before the first letter.
		enabled: open && wanted === text && !tooShort,
		// The list stays while the next one loads.
		placeholderData: keepPreviousData,
	});

	const state = tooShort
		? "tooShort"
		: wanted !== text || found.isPlaceholderData
			? "loading"
			: found.data === undefined
				? found.isError
					? "error"
					: "loading"
				: found.data.options.length === 0
					? "empty"
					: "found";
	const options =
		state === "found" || state === "loading" ? (found.data?.options ?? []) : [];
	const listed = open && options.length > 0;
	const active = options.findIndex((option) => option.id === activeId);
	const listId = `${field.id}-list`;
	const optionId = (index: number) => `${field.id}-option-${index}`;

	// Below the fold of a dialog, the list would open unseen.
	const shown = open ? `${state} ${options.length}` : null;
	useEffect(() => {
		if (shown !== null) popupRef.current?.scrollIntoView({ block: "nearest" });
	}, [shown]);

	const close = () => {
		setOpen(false);
		setTyped(null);
		setActiveId(null);
	};
	const choose = (option: PickerOption | null) => {
		onChange(option);
		close();
	};
	const activate = (index: number) => {
		setActiveId(options[index].id);
		document
			.getElementById(optionId(index))
			?.scrollIntoView({ block: "nearest" });
	};

	const count = formatNumber(
		state === "tooShort" ? minLength : options.length,
		getLocale(),
	);
	const messages = {
		tooShort: () => m.picker_minLength({ count }),
		loading: () => m.picker_loading(),
		error: () => "",
		empty: () => m.picker_empty(),
		found: () =>
			found.data?.more ? m.picker_more({ count }) : m.picker_count({ count }),
	};
	const status = open ? messages[state]() : "";

	const handleKeyDown = (event: KeyboardEvent) => {
		if (event.key === "ArrowDown" || event.key === "ArrowUp") {
			event.preventDefault();
			if (!open) setOpen(true);
			else if (options.length > 0) {
				const down = event.key === "ArrowDown";
				const from = active === -1 && !down ? 0 : active;
				activate((from + (down ? 1 : -1) + options.length) % options.length);
			}
		} else if (event.key === "Enter" && open) {
			// Not the form's submission: the text isn't a choice yet.
			event.preventDefault();
			if (active !== -1) choose(options[active]);
		} else if (event.key === "Escape" && open) {
			// Closes the list only, not the dialog the field is in.
			event.preventDefault();
			close();
		}
	};

	return (
		<Field {...field}>
			{(describedBy, invalid) => (
				// biome-ignore lint/a11y/noStaticElementInteractions: nothing to operate here, it sees the focus leave the field and its list.
				<div
					onBlur={(event) => {
						if (!event.currentTarget.contains(event.relatedTarget)) close();
					}}
				>
					<div className="relative">
						<input
							ref={inputRef}
							id={field.id}
							role="combobox"
							aria-autocomplete="list"
							aria-expanded={listed}
							aria-controls={listed ? listId : undefined}
							aria-activedescendant={
								listed && active !== -1 ? optionId(active) : undefined
							}
							aria-describedby={describedBy}
							aria-invalid={invalid}
							value={typed ?? value?.label ?? ""}
							onChange={(event) => {
								setTyped(event.target.value);
								setActiveId(null);
								setOpen(true);
								if (event.target.value === "" && value !== null) onChange(null);
							}}
							// The first key replaces the choice's name, rather than adding to it.
							onFocus={(event) => {
								if (typed === null) event.currentTarget.select();
							}}
							onClick={(event) => {
								if (!open) event.currentTarget.select();
								setOpen(true);
							}}
							onKeyDown={handleKeyDown}
							placeholder={placeholder}
							maxLength={100}
							autoComplete="off"
							spellCheck={false}
							className={`${inputClass} placeholder:text-muted ${value === null ? "" : "pe-12"}`}
						/>
						{value !== null && (
							<button
								type="button"
								aria-label={m.picker_clear()}
								onClick={() => {
									choose(null);
									inputRef.current?.focus();
								}}
								className="absolute inset-y-0 end-0 flex w-11 cursor-pointer items-center justify-center rounded-lg text-muted hover:text-text-col"
							>
								<X size={16} />
							</button>
						)}
					</div>
					{/* biome-ignore lint/a11y/noStaticElementInteractions: nothing to operate here, a press leaves the focus in the field. */}
					<div
						ref={popupRef}
						onMouseDown={(event) => event.preventDefault()}
						className={
							open
								? "mt-1 rounded-lg border border-border bg-surf text-sm text-text-col shadow-lg"
								: ""
						}
					>
						{listed && (
							<div
								role="listbox"
								id={listId}
								aria-label={field.label}
								// Chrome gives Tab a stop on a list that scrolls, where no key would work.
								tabIndex={-1}
								className={`max-h-60 overflow-y-auto p-1 ${state === "loading" ? "opacity-60" : ""}`}
							>
								{options.map((option, index) => (
									// biome-ignore lint/a11y/useKeyWithClickEvents: the focus stays in the field, whose keys choose.
									<div
										key={option.id}
										id={optionId(index)}
										role="option"
										aria-selected={index === active}
										tabIndex={-1}
										onClick={() => choose(option)}
										className={`group flex min-h-11 cursor-pointer flex-col justify-center rounded-md px-3 py-1.5 ${
											index === active
												? "bg-accent-light text-accent-text"
												: "hover:bg-surf2"
										}`}
									>
										<span className="font-semibold">{option.label}</span>
										{option.detail !== undefined && (
											// The muted color is too faint on the row's background when the option is active or under the mouse.
											<span
												className={`text-xs ${index === active ? "" : "text-muted group-hover:text-text-col"}`}
											>
												{option.detail}
											</span>
										)}
									</div>
								))}
							</div>
						)}
						{open && state === "error" && (
							<div
								role="alert"
								className="flex flex-wrap items-center gap-2 px-3 py-2 text-red-text"
							>
								<p className="min-w-0 flex-1 basis-40">
									{errorMessage(found.error)}
								</p>
								<button
									type="button"
									onClick={() => {
										// The button goes away with the error.
										inputRef.current?.focus();
										void found.refetch();
									}}
									className="min-h-11 cursor-pointer rounded-lg border border-border bg-surf px-4 font-bold text-text-col hover:border-accent-text"
								>
									{m.c_retry()}
								</button>
							</div>
						)}
						{/* Always there, or a screen reader wouldn't read its first text. */}
						<p
							role="status"
							className={
								status === "" || (state === "found" && !found.data?.more)
									? "sr-only"
									: "px-3 py-2 text-xs text-muted"
							}
						>
							{status}
						</p>
					</div>
				</div>
			)}
		</Field>
	);
}
