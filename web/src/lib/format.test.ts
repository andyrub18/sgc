import { describe, expect, it } from "vitest";
import { formatDateTime, formatDay, formatNumber } from "./format";

const instant = "2026-12-11T14:05:09Z";

describe("formatDateTime", () => {
	it("writes the date and time as the language does", () => {
		const options = { dateStyle: "short", timeStyle: "medium" } as const;
		expect(formatDateTime(instant, "fr")).toBe(
			new Intl.DateTimeFormat("fr", options).format(new Date(instant)),
		);
		expect(formatDateTime(instant, "en")).toBe(
			new Intl.DateTimeFormat("en", options).format(new Date(instant)),
		);
	});

	it("writes Haitian Creole as Haiti's French when there's no Creole data", () => {
		const options = { dateStyle: "short", timeStyle: "medium" } as const;
		expect(formatDateTime(instant, "ht")).toBe(
			new Intl.DateTimeFormat(["ht", "fr-HT"], options).format(
				new Date(instant),
			),
		);
		expect(formatDateTime(instant, "ht")).toContain("2026");
	});
});

describe("formatDay", () => {
	it("writes the day itself, wherever the user is", () => {
		expect(formatDay("2027-01-12", "fr")).toBe("12/01/2027");
		expect(formatDay("2027-01-12", "ht")).toBe("12/01/2027");
		expect(formatDay("2027-01-12", "en")).toBe("01/12/2027");
	});
});

describe("formatNumber", () => {
	it("groups digits as the language does", () => {
		expect(formatNumber(1234567, "en")).toBe("1,234,567");
		expect(formatNumber(1234567, "fr")).toBe(
			new Intl.NumberFormat("fr").format(1234567),
		);
		expect(formatNumber(1234567, "fr")).not.toBe("1,234,567");
	});
});
