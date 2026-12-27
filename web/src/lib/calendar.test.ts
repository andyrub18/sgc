import { afterEach, describe, expect, it, vi } from "vitest";
import {
	addDays,
	addMonths,
	dayOf,
	monthWeeks,
	today,
	weekdayOf,
} from "./calendar";

afterEach(() => {
	vi.useRealTimers();
	vi.unstubAllEnvs();
});

describe("dayOf", () => {
	it("knows the days of each month", () => {
		expect(dayOf(2027, 1, 5)).toBe("2027-01-05");
		expect(dayOf(2028, 2, 29)).toBe("2028-02-29");
		expect(dayOf(2027, 2, 29)).toBeNull();
		expect(dayOf(2027, 4, 31)).toBeNull();
		expect(dayOf(2027, 13, 1)).toBeNull();
		expect(dayOf(2027, 0, 1)).toBeNull();
		expect(dayOf(2027, 1, 0)).toBeNull();
	});
});

describe("addDays", () => {
	it("goes over the ends of months and years, and clock changes", () => {
		vi.stubEnv("TZ", "America/Port-au-Prince");
		expect(addDays("2026-12-31", 1)).toBe("2027-01-01");
		expect(addDays("2027-03-01", -1)).toBe("2027-02-28");
		expect(addDays("2027-03-13", 2)).toBe("2027-03-15");
	});
});

describe("addMonths", () => {
	it("keeps the date, or takes the month's last day", () => {
		expect(addMonths("2027-01-12", 1)).toBe("2027-02-12");
		expect(addMonths("2027-01-31", 1)).toBe("2027-02-28");
		expect(addMonths("2027-01-31", -2)).toBe("2026-11-30");
		expect(addMonths("2028-02-29", 12)).toBe("2029-02-28");
	});
});

describe("monthWeeks", () => {
	it("goes from Monday to Sunday, with no day of another month", () => {
		const weeks = monthWeeks("2027-01-12");
		expect(weeks).toHaveLength(5);
		expect(weeks[0]).toEqual([
			null,
			null,
			null,
			null,
			"2027-01-01",
			"2027-01-02",
			"2027-01-03",
		]);
		expect(weeks[4].at(-1)).toBe("2027-01-31");
		expect(weekdayOf("2027-01-31")).toBe(7);
	});

	it("has as many weeks as the month needs", () => {
		// February 2027 is four whole weeks, and May 2027 touches six.
		expect(monthWeeks("2027-02-01")).toHaveLength(4);
		expect(monthWeeks("2027-05-01")).toHaveLength(6);
	});
});

describe("today", () => {
	it("is the user's day, not UTC's", () => {
		vi.stubEnv("TZ", "America/Port-au-Prince");
		vi.useFakeTimers({ now: new Date("2027-01-13T02:00:00Z") });
		expect(today()).toBe("2027-01-12");
	});
});
