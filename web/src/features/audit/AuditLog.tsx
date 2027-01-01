// biome-ignore-all lint/a11y/noRedundantRoles: a browser may forget that a table is one once CSS shows its parts another way, as the narrow screens' blocks.
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { useNavigate } from "@tanstack/react-router";
import { ScrollText } from "lucide-react";
import { lazy, type ReactNode, Suspense, useState } from "react";
import EmptyState from "#/components/EmptyState";
import ErrorNotice from "#/components/ErrorNotice";
import Skeleton from "#/components/Skeleton";
import { formatDateTime, formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import { AuditFilters } from "./AuditFilters";
import { actionLabel } from "./actions";
import { auditFilter, filterParams } from "./filter";
import { type AuditEntry, auditEntriesQuery, auditPageParams } from "./queries";
import type { AuditShown } from "./shown";

const AuditDetails = lazy(() => import("./AuditDetails"));

const pagerButton =
	"min-h-11 rounded-lg border border-border bg-surf px-4 text-sm font-bold text-text-col cursor-pointer hover:border-accent disabled:cursor-default disabled:opacity-50 disabled:hover:border-border focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text";

type Column = {
	key: string;
	title: () => string;
	cell: (entry: AuditEntry) => ReactNode;
};

const columns: readonly Column[] = [
	{
		key: "when",
		title: m.audit_col_when,
		cell: ({ occurredAt }) => (
			<time
				dateTime={occurredAt}
				title={occurredAt}
				className="whitespace-nowrap"
			>
				{formatDateTime(occurredAt, getLocale())}
			</time>
		),
	},
	{
		key: "action",
		title: m.audit_col_action,
		cell: ({ action }) => (
			<span className="font-semibold">{actionLabel(action)}</span>
		),
	},
	{
		key: "actor",
		title: m.audit_col_actor,
		// No actor is the system; an actor without a name shows their id.
		cell: ({ actorDisplay, actorUserId }) =>
			actorDisplay ??
			(actorUserId === null ? (
				m.audit_system()
			) : (
				<span className="font-mono text-xs">{actorUserId}</span>
			)),
	},
	{
		key: "subject",
		title: m.audit_col_subject,
		cell: ({ subjectDisplay }) => subjectDisplay ?? "—",
	},
	{
		key: "details",
		title: m.audit_col_details,
		cell: (entry) => (
			<Suspense fallback={<Skeleton className="h-4 w-24" />}>
				<AuditDetails entry={entry} />
			</Suspense>
		),
	},
	{
		key: "ip",
		title: m.audit_col_ip,
		cell: ({ ip }) => <span className="font-mono text-xs">{ip ?? "—"}</span>,
	},
];

/** The cursors of the pages gone through, with the filter they're of. */
type Visited = { filterKey: string; cursors: string[] };

/**
 * The audit log, newest first, a page at a time (F4). The server pages by cursor without a total, so the page keeps the cursors it went
 * through to go back. The address holds the filter, which the server applies, so that it can be kept or sent to a colleague.
 */
export function AuditLog({ shown }: { shown: AuditShown }) {
	const navigate = useNavigate();
	const filter = auditFilter(shown);
	const params = filterParams(filter);
	// The cursors that led to the current page: none on the first page, which another filter starts again at.
	const filterKey = JSON.stringify(params);
	const [visited, setVisited] = useState<Visited>({ filterKey, cursors: [] });
	const cursors = visited.filterKey === filterKey ? visited.cursors : [];
	const goTo = (next: string[]) => setVisited({ filterKey, cursors: next });

	const entries = useQuery({
		...auditEntriesQuery(auditPageParams(params, cursors.at(-1))),
		// The current page stays on screen while the next one loads.
		placeholderData: keepPreviousData,
	});
	const items = entries.data?.items ?? [];

	const nextCursor = entries.isPlaceholderData
		? null
		: (entries.data?.nextCursor ?? null);
	// With nothing to show meanwhile.
	const loading =
		entries.isPending || (entries.isPlaceholderData && items.length === 0);
	const nothing =
		!loading && !entries.isError && cursors.length === 0 && items.length === 0;

	return (
		<div className="grid gap-4">
			<AuditFilters
				filter={filter}
				// From the address as it is then: another part of it may have changed since.
				onShow={(next) =>
					void navigate({
						to: "/audit",
						search: (current) => ({ ...current, ...next }),
						replace: true,
					})
				}
			/>

			{entries.isError && (
				<ErrorNotice
					error={entries.error}
					onRetry={() => void entries.refetch()}
				/>
			)}

			{/* Always there, or a screen reader wouldn't read its first text. */}
			<div role="status" className="empty:sr-only">
				{nothing && (
					<EmptyState
						icon={ScrollText}
						title={filterKey === "{}" ? m.audit_empty() : m.audit_none()}
					/>
				)}
			</div>

			{loading && (
				<div className="grid gap-2" aria-hidden="true">
					{[0, 1, 2, 3, 4].map((row) => (
						<Skeleton key={row} className="h-10" />
					))}
				</div>
			)}

			{items.length > 0 && (
				<div
					className={`@container overflow-x-auto rounded-xl border border-border bg-surf ${entries.isPlaceholderData ? "opacity-60" : ""}`}
				>
					{/* Without the room for its columns, each entry is a block, with each column's title next to its value. */}
					<table
						role="table"
						className="block w-full text-left text-sm text-text-col @3xl:table"
						aria-busy={entries.isPlaceholderData}
					>
						<caption className="sr-only">{m.audit_caption()}</caption>
						<thead
							role="rowgroup"
							className="sr-only @3xl:not-sr-only @3xl:table-header-group @3xl:bg-surf2"
						>
							<tr role="row">
								{columns.map(({ key, title }) => (
									<th
										key={key}
										role="columnheader"
										scope="col"
										className="px-3 py-2 text-xs font-bold uppercase tracking-wide text-subtle"
									>
										{title()}
									</th>
								))}
							</tr>
						</thead>
						<tbody role="rowgroup" className="block @3xl:table-row-group">
							{items.map((entry) => (
								<tr
									key={entry.id}
									role="row"
									className="grid gap-1 border-t border-border px-3 py-3 first:border-t-0 @3xl:table-row @3xl:first:border-t"
								>
									{columns.map(({ key, title, cell }) => (
										<td
											key={key}
											role="cell"
											data-label={title()}
											className="grid grid-cols-[5.5rem_minmax(0,1fr)] items-baseline gap-x-2 before:text-xs before:text-subtle before:content-[attr(data-label)] empty:before:content-none @3xl:table-cell @3xl:px-3 @3xl:py-2.5 @3xl:align-top @3xl:before:content-none"
										>
											{cell(entry)}
										</td>
									))}
								</tr>
							))}
						</tbody>
					</table>
				</div>
			)}

			{!nothing && (
				<div className="flex flex-wrap items-center justify-between gap-3">
					<button
						type="button"
						onClick={() => goTo(cursors.slice(0, -1))}
						disabled={cursors.length === 0}
						className={pagerButton}
					>
						{m.audit_prev()}
					</button>
					<span aria-live="polite" className="text-sm text-muted">
						{m.audit_page({
							page: formatNumber(cursors.length + 1, getLocale()),
						})}
					</span>
					<button
						type="button"
						onClick={() => {
							if (nextCursor !== null) goTo([...cursors, nextCursor]);
						}}
						disabled={nextCursor === null}
						className={pagerButton}
					>
						{m.audit_next()}
					</button>
				</div>
			)}
		</div>
	);
}
