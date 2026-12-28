import { m } from "#/paraglide/messages";

/** The files an import takes, in the order it reads them. */
export const importFiles = ["units", "positions", "people"] as const;
export type ImportFile = (typeof importFiles)[number];

/** The files of an import: at least one. */
export type ChosenFiles = Partial<Record<ImportFile, File>>;

/** The largest file the API reads (B7). */
export const maxFileBytes = 2 * 1024 * 1024;

export const fileLabels: Record<ImportFile, () => string> = {
	units: m.import_units,
	positions: m.import_positions,
	people: m.import_people,
};

export const fileDescriptions: Record<ImportFile, () => string> = {
	units: m.import_unitsDesc,
	positions: m.import_positionsDesc,
	people: m.import_peopleDesc,
};

/** The columns each file must have, as the API names them, and what goes in each. */
export const fileColumns: Record<
	ImportFile,
	readonly (readonly [name: string, help: () => string])[]
> = {
	units: [
		["code", m.import_col_code],
		["name", m.import_col_name],
		["type", m.organization_typeHint],
		["parent_code", m.import_col_parent],
	],
	positions: [
		["code", m.import_col_code],
		["title", m.import_col_title],
		["unit_code", m.import_col_unit],
		["reports_to_code", m.import_col_reportsTo],
		["unit_head", m.import_col_unitHead],
	],
	people: [
		["email", m.import_col_email],
		["first_name", m.import_col_firstName],
		["last_name", m.import_col_lastName],
		["language", m.import_col_language],
		["position_code", m.import_col_position],
		["kind", m.import_col_kind],
		["start_date", m.import_col_startDate],
	],
};

/**
 * The address of a file with the header line alone, to fill in: an example line could be imported by mistake, or send an invitation.
 * Excel only opens a CSV file in columns with the separator of the computer's region: a semicolon where numbers have a decimal comma.
 * The mark at its start tells Excel that it's in UTF-8. The API reads both separators, with the mark or without.
 */
export function templateUrl(file: ImportFile, region?: string): string {
	const decimal = new Intl.NumberFormat(region)
		.formatToParts(1.5)
		.find(({ type }) => type === "decimal")?.value;
	const header = fileColumns[file]
		.map(([name]) => name)
		.join(decimal === "," ? ";" : ",");
	return `data:text/csv;charset=utf-8,${encodeURIComponent(`\uFEFF${header}\r\n`)}`;
}

/** A chosen file that the browser can't read any more: it was changed, moved or deleted since. */
export class UnreadableFileError extends Error {
	readonly file: ImportFile;

	constructor(file: ImportFile, cause: unknown) {
		super(`The ${file} file can't be read.`, { cause });
		this.name = "UnreadableFileError";
		this.file = file;
	}
}

/**
 * Copies of the files as they are now. The import then sends what the check read, even when someone saves the file again in between.
 */
export async function readFiles(chosen: ChosenFiles): Promise<ChosenFiles> {
	const copies: ChosenFiles = {};
	for (const kind of importFiles) {
		const file = chosen[kind];
		if (file === undefined) continue;
		try {
			const content = await file.arrayBuffer();
			copies[kind] = new File([content], file.name, { type: "text/csv" });
		} catch (error) {
			throw new UnreadableFileError(kind, error);
		}
	}
	return copies;
}
