import type { ReactNode } from "react";
import Card from "#/components/Card";
import { formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import { type ChosenFiles, fileLabels, type ImportFile } from "./files";
import type { Report } from "./report";

type CountsProps = {
	files: ChosenFiles;
	/** What the import would do, or did. */
	report: Omit<Report, "errors">;
};

/** What the lines of each file do. */
export function Counts({ files, report }: CountsProps) {
	const { units, positions, people, toInvite } = report;
	return (
		<div className="grid items-start gap-4 sm:grid-cols-2 lg:grid-cols-3">
			{[["units", units] as const, ["positions", positions] as const].map(
				([kind, counts]) =>
					counts && (
						<FileCounts key={kind} kind={kind} name={files[kind]?.name}>
							<Count label={m.import_created()} value={counts.created} />
							<Count label={m.import_updated()} value={counts.updated} />
							<Count label={m.import_unchanged()} value={counts.unchanged} />
						</FileCounts>
					),
			)}
			{people && (
				<FileCounts kind="people" name={files.people?.name}>
					<Count label={m.import_invitations()} value={toInvite} />
					<Count label={m.import_assignments()} value={people.created} />
					<Count label={m.import_unchanged()} value={people.unchanged} />
				</FileCounts>
			)}
		</div>
	);
}

type FileCountsProps = {
	kind: ImportFile;
	name: string | undefined;
	children: ReactNode;
};

function FileCounts({ kind, name, children }: FileCountsProps) {
	return (
		<Card className="grid gap-2 p-4 text-sm text-text-col">
			<h3 className="font-extrabold">{fileLabels[kind]()}</h3>
			<p className="wrap-anywhere text-muted">{name}</p>
			<dl className="grid gap-1">{children}</dl>
		</Card>
	);
}

function Count({ label, value }: { label: string; value: number }) {
	return (
		<div className="flex justify-between gap-4">
			<dt>{label}</dt>
			<dd className="font-bold tabular-nums">
				{formatNumber(value, getLocale())}
			</dd>
		</div>
	);
}
