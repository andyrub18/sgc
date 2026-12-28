import { useRef, useState } from "react";
import { flushSync } from "react-dom";
import Button from "#/components/Button";
import { formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import { fileLabels } from "./files";
import { lineMessage } from "./line-message";
import type { ImportError } from "./report";

/** How many errors show at first, and how many more each time: a file of 5,000 lines can have more errors than a page can draw. */
export const errorsAtOnce = 100;

/** Where each error is in the files, and what it is. */
export function ErrorTable({ errors }: { errors: readonly ImportError[] }) {
	const locale = getLocale();
	const [shown, setShown] = useState(errorsAtOnce);
	const rows = useRef<HTMLTableSectionElement>(null);
	const left = errors.length - shown;

	function showMore() {
		flushSync(() => setShown(shown + errorsAtOnce));
		// The reading goes on at the first of the new lines, even once the button is gone.
		(rows.current?.children[shown] as HTMLElement | undefined)?.focus();
	}

	const header = "px-3 py-2 text-xs font-bold uppercase tracking-wide";
	return (
		<div className="grid gap-3">
			<section
				aria-label={m.import_errorsTable()}
				// It scrolls sideways on a small screen, with the keyboard too.
				// biome-ignore lint/a11y/noNoninteractiveTabindex: a region that scrolls takes the focus (WCAG 2.2, 2.1.1).
				tabIndex={0}
				className="overflow-x-auto rounded-xl border border-border bg-surf focus-visible:outline-2 focus-visible:outline-accent-text"
			>
				<table className="w-full min-w-2xl text-left text-sm text-text-col">
					<caption className="sr-only">{m.import_errorsTable()}</caption>
					<thead className="bg-surf2">
						<tr>
							<th scope="col" className={header}>
								{m.import_errorFile()}
							</th>
							<th scope="col" className={header}>
								{m.import_errorLine()}
							</th>
							<th scope="col" className={header}>
								{m.import_errorColumn()}
							</th>
							<th scope="col" className={header}>
								{m.import_errorMessage()}
							</th>
						</tr>
					</thead>
					<tbody ref={rows}>
						{errors.slice(0, shown).map((error) => (
							<tr
								key={`${error.file} ${error.line} ${error.column} ${error.code}`}
								tabIndex={-1}
								className="border-t border-border align-top outline-none"
							>
								<td className="px-3 py-2.5">{fileLabels[error.file]()}</td>
								<td className="px-3 py-2.5 tabular-nums">
									{error.line ?? "—"}
								</td>
								<td className="px-3 py-2.5">
									{error.column === null ? (
										"—"
									) : (
										<span className="font-mono text-xs">{error.column}</span>
									)}
								</td>
								<td className="px-3 py-2.5">{lineMessage(error)}</td>
							</tr>
						))}
					</tbody>
				</table>
			</section>
			{left > 0 && (
				<div>
					<Button
						type="button"
						v="outline"
						className="min-h-11"
						onClick={showMore}
					>
						{m.import_moreErrors({ count: formatNumber(left, locale) })}
					</Button>
				</div>
			)}
		</div>
	);
}
