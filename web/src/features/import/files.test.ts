import { readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import {
	fileColumns,
	importFiles,
	readFiles,
	templateUrl,
	UnreadableFileError,
} from "./files";

// Not `new URL(…, import.meta.url)`: Vite turns that into the URL it serves the file at.
const demoBank = path.resolve(
	path.dirname(fileURLToPath(import.meta.url)),
	"../../../../deploy/demo/bank",
);

const downloaded = (url: string) =>
	decodeURIComponent(url.replace("data:text/csv;charset=utf-8,", ""));

describe("the templates", () => {
	// The API's own tests import the demo bank's files, so these are the columns it asks for.
	it.each(importFiles)("have the columns of the demo bank, for %s", (kind) => {
		const [header] = readFileSync(
			path.join(demoBank, `${kind}.csv`),
			"utf8",
		).split(/\r?\n/);

		expect(fileColumns[kind].map(([name]) => name)).toEqual(header.split(","));
	});

	it("open in columns in Excel, in UTF-8, where numbers have a decimal comma or a point", () => {
		expect(downloaded(templateUrl("units", "fr-HT"))).toBe(
			"\uFEFFcode;name;type;parent_code\r\n",
		);
		expect(downloaded(templateUrl("units", "en-US"))).toBe(
			"\uFEFFcode,name,type,parent_code\r\n",
		);
	});
});

describe("reading the files", () => {
	it("copies what they hold, with their names", async () => {
		const chosen = {
			units: new File(["code"], "nos unités.csv"),
			people: undefined,
		};

		const files = await readFiles(chosen);

		expect(Object.keys(files)).toEqual(["units"]);
		expect(files.units).not.toBe(chosen.units);
		expect(files.units?.name).toBe("nos unités.csv");
		expect(await files.units?.text()).toBe("code");
	});

	it("says which file can't be read any more", async () => {
		const changed = new File(["code"], "positions.csv");
		changed.arrayBuffer = () => Promise.reject(new DOMException("changed"));

		const reading = readFiles({
			units: new File(["code"], "units.csv"),
			positions: changed,
		});

		await expect(reading).rejects.toBeInstanceOf(UnreadableFileError);
		await expect(reading).rejects.toMatchObject({ file: "positions" });
	});
});
