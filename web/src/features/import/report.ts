import type { components } from "#/api/schema";
import { fileColumns, importFiles } from "./files";

export type OrgChartReport = components["schemas"]["ImportReport"];
export type InvitationsReport = components["schemas"]["InvitationImportReport"];
export type ImportError = components["schemas"]["ImportError"];

/** What an import would do, or did, and why it can't. */
export type Report = Pick<OrgChartReport, "units" | "positions" | "people"> & {
	/** The people to invite first. */
	toInvite: number;
	/** By file, line and column. */
	errors: readonly ImportError[];
};

/** The errors of the people file that the invitations' import gives, as the org chart's import writes them. */
export const peopleErrors = (
	errors: InvitationsReport["errors"],
): ImportError[] => errors.map((error) => ({ file: "people", ...error }));

/**
 * One report from the two dry runs. Both read the people file, one for the invitations and the other for the positions: what they both find,
 * such as an address that isn't valid, shows once.
 */
export function mergeReports(
	chart: OrgChartReport,
	invitations?: InvitationsReport,
): Report {
	const errors = new Map(
		[...chart.errors, ...peopleErrors(invitations?.errors ?? [])].map(
			(error) => [
				[error.file, error.line, error.column, error.code].join(" "),
				error,
			],
		),
	);
	return {
		units: chart.units,
		positions: chart.positions,
		people: chart.people,
		// The invitations' own count, when they were asked: they are the ones that go out.
		toInvite: invitations?.toInvite ?? chart.people?.toInvite ?? 0,
		errors: [...errors.values()].sort(byPlace),
	};
}

// What concerns the whole file comes before its lines.
function byPlace(a: ImportError, b: ImportError): number {
	return (
		importFiles.indexOf(a.file) - importFiles.indexOf(b.file) ||
		(a.line ?? 0) - (b.line ?? 0) ||
		columnIndex(a) - columnIndex(b)
	);
}

const columnIndex = ({ file, column }: ImportError) =>
	fileColumns[file].findIndex(([name]) => name === column);

/** Whether a file couldn't be read as CSV, or lacks a column. The API then checks no line: the counts mean nothing, and more errors may follow. */
export const isUnread = ({ errors }: Report): boolean =>
	errors.some(({ code }) => code.startsWith("csv."));

/** Whether the import would change nothing. */
export const changesNothing = ({
	units,
	positions,
	people,
	toInvite,
}: Report): boolean =>
	[units, positions].every(
		(file) => file === null || file.created + file.updated === 0,
	) &&
	(people === null || people.created === 0) &&
	toInvite === 0;
