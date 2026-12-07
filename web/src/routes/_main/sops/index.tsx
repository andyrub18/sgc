import { useQuery } from "@tanstack/react-query";
import { createFileRoute, useNavigate } from "@tanstack/react-router";
import {
	createColumnHelper,
	flexRender,
	getCoreRowModel,
	useReactTable,
} from "@tanstack/react-table";
import { Archive, Edit, Eye, FileText, History, Plus } from "lucide-react";
import { useState } from "react";
import Button from "#/components/Button";
import Card from "#/components/Card";
import StatusBadge from "#/components/StatusBadge";
import type { DocumentRow, SortDir } from "#/lib/document";
import { getDocuments } from "#/lib/document";
import { m } from "#/paraglide/messages";
import type { StatusKey } from "#/types";

export const Route = createFileRoute("/_main/sops/")({
	component: SOPs,
});

type StatusFilter = StatusKey | "all";

const STATUS_TABS: StatusFilter[] = [
	"all",
	"draft",
	"under_revision",
	"published",
	"archived",
];

const tabLabel = (tab: StatusFilter): string => {
	switch (tab) {
		case "all":
			return m.tab_all();
		case "draft":
			return m.status_draft();
		case "under_revision":
			return m.status_under_revision();
		case "published":
			return m.status_published();
		case "archived":
			return m.status_archived();
	}
};

const PAGE_SIZE = 20;

const col = createColumnHelper<DocumentRow>();

const columns = [
	col.accessor("title", {
		header: () => m.cols_title(),
		cell: (info) => {
			const row = info.row.original;
			const isArchived = row.status === "archived";
			return (
				<div className="flex items-center gap-2.5 min-w-0">
					<div
						className={[
							"w-8 h-8 rounded-[9px] flex items-center justify-center shrink-0",
							isArchived ? "bg-surf2" : "bg-accent-light",
						].join(" ")}
					>
						<FileText
							size={14}
							color={isArchived ? "var(--subtle)" : "var(--accentT)"}
						/>
					</div>
					<div className="min-w-0">
						<div className="text-sm font-bold text-text-col overflow-hidden text-ellipsis whitespace-nowrap">
							{row.title}
						</div>
						<div className="text-xs text-muted">{row.author}</div>
					</div>
				</div>
			);
		},
	}),
	col.accessor("type", {
		header: () => m.cols_type(),
		cell: (info) => (
			<span className="text-xs text-muted">{info.getValue()}</span>
		),
	}),
	col.accessor("version", {
		header: () => m.cols_version(),
		cell: (info) => (
			<span className="font-mono text-xs text-muted">v{info.getValue()}</span>
		),
	}),
	col.accessor("updatedAt", {
		header: () => m.cols_date(),
		cell: (info) => (
			<span className="text-xs text-muted">
				{new Date(info.getValue()).toLocaleDateString()}
			</span>
		),
	}),
	col.accessor("status", {
		header: () => m.cols_status(),
		cell: (info) => <StatusBadge status={info.getValue()} />,
	}),
];

export default function SOPs() {
	const navigate = useNavigate();
	const [activeTab, setActiveTab] = useState<StatusFilter>("all");
	const [page, setPage] = useState(1);
	const [sortBy] = useState<"title" | "updatedAt" | "version" | "status">(
		"updatedAt",
	);
	const [sortDir] = useState<SortDir>("desc");

	const { data, isLoading } = useQuery({
		queryKey: ["documents", activeTab, page, sortBy, sortDir],
		queryFn: () =>
			getDocuments({
				data: {
					page,
					pageSize: PAGE_SIZE,
					status: activeTab === "all" ? undefined : activeTab,
					sortBy: sortBy as "title" | "updatedAt" | "version" | "status",
					sortDir,
				},
			}),
	});

	const table = useReactTable({
		data: data?.rows ?? [],
		columns: [
			...columns,
			col.display({
				id: "actions",
				header: () => m.cols_actions(),
				cell: (info) => {
					const row = info.row.original;
					const isArchived = row.status === "archived";
					return (
						<div className="flex gap-1">
							<Button
								sm
								v="ghost"
								icon={<Eye size={12} />}
								aria-label={m.c_view()}
							/>
							{!isArchived && (
								<Button
									sm
									v="ghost"
									icon={<Edit size={12} />}
									aria-label={m.c_edit()}
									onClick={() => navigate({ to: "/sops/create" })}
								/>
							)}
							{!isArchived && (
								<Button
									sm
									v="ghost"
									icon={<History size={12} />}
									aria-label="History"
								/>
							)}
							{!isArchived && (
								<Button
									sm
									v="ghost"
									icon={<Archive size={12} />}
									aria-label={m.c_archive()}
								/>
							)}
						</div>
					);
				},
			}),
		],
		getCoreRowModel: getCoreRowModel(),
		manualPagination: true,
		manualSorting: true,
		rowCount: data?.total ?? 0,
	});

	const totalPages = data ? Math.ceil(data.total / PAGE_SIZE) : 1;

	function handleTabChange(tab: StatusFilter) {
		setActiveTab(tab);
		setPage(1);
	}

	return (
		<div className="p-5 flex flex-col gap-4">
			{/* Header */}
			<div className="flex flex-wrap justify-between items-center gap-2">
				<div className="flex gap-0.5 bg-surf2 rounded-[10px] p-0.5 border border-border-col">
					{STATUS_TABS.map((tab) => (
						<button
							key={tab}
							type="button"
							onClick={() => handleTabChange(tab)}
							className={[
								"px-3 py-1 rounded-lg text-xs font-bold border-none cursor-pointer",
								activeTab === tab
									? "bg-accent text-white"
									: "bg-transparent text-muted",
							].join(" ")}
						>
							{tabLabel(tab)}
						</button>
					))}
				</div>
				<Button
					icon={<Plus size={13} />}
					onClick={() => navigate({ to: "/sops/create" })}
				>
					{m.c_newSop()}
				</Button>
			</div>

			{/* Table */}
			<Card className="overflow-x-auto">
				<table className="w-full min-w-175 border-collapse">
					<thead>
						{table.getHeaderGroups().map((hg) => (
							<tr
								key={hg.id}
								className="border-b border-border-col text-xs font-extrabold text-subtle tracking-wider"
							>
								{hg.headers.map((header) => (
									<th
										key={header.id}
										className="px-4 py-2 text-left font-extrabold"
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
						{isLoading ? (
							<tr>
								<td
									colSpan={columns.length + 1}
									className="px-4 py-8 text-center text-sm text-muted"
								>
									Loading…
								</td>
							</tr>
						) : table.getRowModel().rows.length === 0 ? (
							<tr>
								<td
									colSpan={columns.length + 1}
									className="px-4 py-8 text-center text-sm text-muted"
								>
									No documents found.
								</td>
							</tr>
						) : (
							table.getRowModel().rows.map((row, i) => (
								<tr
									key={row.id}
									className={[
										"items-center",
										i < table.getRowModel().rows.length - 1
											? "border-b border-border-col"
											: "",
										row.original.status === "archived" ? "opacity-70" : "",
									].join(" ")}
								>
									{row.getVisibleCells().map((cell) => (
										<td key={cell.id} className="px-4 py-3">
											{flexRender(
												cell.column.columnDef.cell,
												cell.getContext(),
											)}
										</td>
									))}
								</tr>
							))
						)}
					</tbody>
				</table>
			</Card>

			{/* Pagination */}
			{totalPages > 1 && (
				<div className="flex items-center justify-end gap-2">
					<Button
						sm
						v="outline"
						disabled={page <= 1}
						onClick={() => setPage((p) => p - 1)}
					>
						← Prev
					</Button>
					<span className="text-xs text-muted">
						{page} / {totalPages}
					</span>
					<Button
						sm
						v="outline"
						disabled={page >= totalPages}
						onClick={() => setPage((p) => p + 1)}
					>
						Next →
					</Button>
				</div>
			)}
		</div>
	);
}
