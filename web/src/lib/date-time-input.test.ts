import { afterAll, beforeAll, describe, expect, it, vi } from "vitest";
import en from "../../messages/en.json";
import fr from "../../messages/fr.json";
import ht from "../../messages/ht.json";
import {
	type DateOrder,
	parseDay,
	parseTime,
	toInstant,
} from "./date-time-input";
import { dateOrder } from "./format";

const dayFirst: DateOrder = ["day", "month", "year"];
const monthFirst: DateOrder = ["month", "day", "year"];

describe("parseDay", () => {
	it.each([
		"12/01/2027",
		"12/1/2027",
		"12-01-2027",
		"12.01.2027",
		"12 01 2027",
		" 12012027 ",
	])("reads %j in the language's order", (text) => {
		expect(parseDay(text, dayFirst)).toBe("2027-01-12");
		expect(parseDay(text, monthFirst)).toBe("2027-12-01");
	});

	it.each([
		["nothing", ""],
		["half a date", "12/01"],
		["a year being typed", "12/01/20"],
		["a year of two digits", "120127"],
		["a year too long", "12/01/20277"],
		["a day that doesn't exist", "31/02/2027"],
		["the month before the day", "01/31/2027"],
		["words", "12 janvier 2027"],
	])("refuses %s", (_, text) => {
		expect(parseDay(text, dayFirst)).toBeNull();
	});

	it("asks for the order that the language writes", () => {
		const letters = { day: /[jd]/, month: /m/, year: /[ay]/ };
		for (const [locale, { date_format }] of [
			["fr", fr],
			["ht", ht],
			["en", en],
		] as const) {
			const parts = date_format.split("/");
			expect(parts).toHaveLength(3);
			for (const [index, part] of dateOrder(locale).entries()) {
				expect(parts[index]).toMatch(letters[part]);
			}
		}
		expect(dateOrder("fr")).toEqual(dayFirst);
		expect(dateOrder("ht")).toEqual(dayFirst);
		expect(dateOrder("en")).toEqual(dayFirst);
	});
});

describe("parseTime", () => {
	it.each([
		["8", "08:00"],
		["8:30", "08:30"],
		["08:30", "08:30"],
		["8h", "08:00"],
		["8h30", "08:30"],
		["8.30", "08:30"],
		["0830", "08:30"],
		["830", "08:30"],
		["23:59", "23:59"],
		["0:05", "00:05"],
		["8:30 PM", "20:30"],
		// A narrow no-break space, as browsers write English times.
		["08:30\u202fPM", "20:30"],
		["8 a.m.", "08:00"],
		["12:15 am", "00:15"],
		["12 pm", "12:00"],
	])("reads %j", (text, time) => {
		expect(parseTime(text)).toBe(time);
	});

	it.each([
		"",
		"24:00",
		"8:60",
		"8:3",
		"13 PM",
		"0 am",
		"noon",
		"8:30:15",
	])("refuses %j", (text) => {
		expect(parseTime(text)).toBeNull();
	});
});

describe("toInstant", () => {
	// Haiti: UTC−5, and UTC−4 in summer.
	beforeAll(() => {
		vi.stubEnv("TZ", "America/Port-au-Prince");
	});
	afterAll(() => {
		vi.unstubAllEnvs();
	});

	it.each([
		["in winter", "2027-01-12", "08:00", "2027-01-12T13:00:00.000Z"],
		["in summer", "2027-07-01", "08:00", "2027-07-01T12:00:00.000Z"],
		["that the clocks skip", "2027-03-14", "02:30", "2027-03-14T07:30:00.000Z"],
		["that they repeat", "2027-11-07", "01:30", "2027-11-07T05:30:00.000Z"],
	])("reads a time %s in the user's time zone", (_, day, time, instant) => {
		expect(toInstant(day, time)).toBe(instant);
	});
});
