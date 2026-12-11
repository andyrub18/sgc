import { keepPreviousData, useQuery } from "@tanstack/react-query";
import {
	createColumnHelper,
	flexRender,
	getCoreRowModel,
	useReactTable,
} from "@tanstack/react-table";
import { ScrollText } from "lucide-react";
import { useState } from "react";
import { errorMessage } from "#/api/error-messages";
import EmptyState from "#/components/EmptyState";
import Skeleton from "#/components/Skeleton";
import { formatDateTime, formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import { AuditDetails, actionLabel } from "./details";
import { type AuditEntry, auditEntriesQuery, auditPageParams } from "./queries";

const column = createColumnHelper<AuditEntry>();

const pagerButton =
	"min-h-11 rounded-lg border border-border bg-surf px-4 text-sm font-bold text-text-col cursor-pointer hover:border-accent disabled:cursor-default disabled:opacity-50 disabled:hover:border-border focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text";

/**
 * The audit log, newest first, a page at a time (F4). The server pages by cursor without a total, so the page keeps the cursors it went
 * through to go back.
 */
export function AuditLog() {
	const locale = getLocale();
	// The cursors that led to the current page: none on the first page.
	const [cursors, setCursors] = useState<string[]>([]);
	const entries = useQuery({
		...auditEntriesQuery(auditPageParams(cursors.at(-1))),
		// The current page stays on screen while the next one loads.
		placeholderData: keepPreviousData,
	});

	const columns = [
		column.accessor("occurredAt", {
			header: m.audit_col_when(),
			cell: ({ getValue }) => (
				<time
					dateTime={getValue()}
					title={getValue()}
					className="whitespace-nowrap"
				>
					{formatDateTime(getValue(), locale)}
				</time>
			),
		}),
		column.accessor("action", {
			header: m.audit_col_action(),
			cell: ({ getValue }) => (
				<span className="font-semibold">{actionLabel(getValue())}</span>
			),
		}),
		column.display({
			id: "actor",
			header: m.audit_col_actor(),
			// No actor is the system; an actor without a name shows their id.
			cell: ({ row: { original } }) =>
				original.actorDisplay ??
				(original.actorUserId === null ? (
					m.audit_system()
				) : (
					<span className="font-mono text-xs">{original.actorUserId}</span>
				)),
		}),
		column.accessor("subjectDisplay", {
			header: m.audit_col_subject(),
			cell: ({ getValue }) => getValue() ?? "—",
		}),
		column.display({
			id: "details",
			header: m.audit_col_details(),
			cell: ({ row: { original } }) => <AuditDetails entry={original} />,
		}),
		column.accessor("ip", {
			header: m.audit_col_ip(),
			cell: ({ getValue }) => (
				<span className="font-mono text-xs">{getValue() ?? "—"}</span>
			),
		}),
	];

	const table = useReactTable({
		data: entries.data?.items ?? [],
		columns,
		getCoreRowModel: getCoreRowModel(),
		getRowId: (entry) => entry.id,
		manualPagination: true,
	});

	const nextCursor = entries.isPlaceholderData
		? null
		: (entries.data?.nextCursor ?? null);
	const firstPageIsEmpty =
		cursors.length === 0 && entries.data?.items.length === 0;

	return (
		<div className="grid gap-3">
			{entries.isError && (
				<div
					role="alert"
					className="flex flex-wrap items-center gap-3 rounded-xl border border-border bg-red-light px-4 py-3 text-sm text-red-text"
				>
					<p className="min-w-0 flex-1 basis-60">
						{errorMessage(entries.error)}
					</p>
					<button
						type="button"
						onClick={() => void entries.refetch()}
						className={pagerButton}
					>
						{m.c_retry()}
					</button>
				</div>
			)}

			{entries.isPending ? (
				<div className="grid gap-2" aria-hidden="true">
					{[0, 1, 2, 3, 4].map((row) => (
						<Skeleton key={row} className="h-10" />
					))}
				</div>
			) : firstPageIsEmpty ? (
				<EmptyState icon={ScrollText} title={m.audit_empty()} />
			) : (
				entries.data && (
					<div className="overflow-x-auto rounded-xl border border-border bg-surf">
						<table
							className="w-full min-w-3xl text-left text-sm text-text-col"
							aria-busy={entries.isPlaceholderData}
						>
							<caption className="sr-only">{m.audit_caption()}</caption>
							<thead className="bg-surf2">
								{table.getHeaderGroups().map((group) => (
									<tr key={group.id}>
										{group.headers.map((header) => (
											<th
												key={header.id}
												scope="col"
												className="px-3 py-2 text-xs font-bold uppercase tracking-wide text-subtle"
											>
												{flexRender(
													header.column.columnDef.header,
													header.getContext(),
												)}
											</th>
										))}
									</tr>
								))}
							</thead>
							<tbody>
								{table.getRowModel().rows.map((row) => (
									<tr key={row.id} className="border-t border-border">
										{row.getVisibleCells().map((cell) => (
											<td key={cell.id} className="px-3 py-2.5 align-top">
												{flexRender(
													cell.column.columnDef.cell,
													cell.getContext(),
												)}
											</td>
										))}
									</tr>
								))}
							</tbody>
						</table>
					</div>
				)
			)}

			{!firstPageIsEmpty && (
				<div className="flex flex-wrap items-center justify-between gap-3">
					<button
						type="button"
						onClick={() => setCursors((visited) => visited.slice(0, -1))}
						disabled={cursors.length === 0}
						className={pagerButton}
					>
						{m.audit_prev()}
					</button>
					<span aria-live="polite" className="text-sm text-muted">
						{m.audit_page({ page: formatNumber(cursors.length + 1, locale) })}
					</span>
					<button
						type="button"
						onClick={() => {
							if (nextCursor !== null) {
								setCursors((visited) => [...visited, nextCursor]);
							}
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
