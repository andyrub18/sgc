import { describe, expect, it } from "vitest";
import { usersShown } from "./shown";

describe("what the address asks the users list for", () => {
	it("is a search, a filter, both or neither", () => {
		expect(usersShown({ search: "marie", show: "notSent" })).toEqual({
			search: "marie",
			show: "notSent",
		});
		expect(usersShown({ show: "active" })).toEqual({ show: "active" });
		expect(usersShown({})).toEqual({});
	});

	it("takes a number typed in the address as a text", () => {
		// The router reads `?search=509` as a number.
		expect(usersShown({ search: 509 })).toEqual({ search: "509" });
	});

	it("leaves out what no list has", () => {
		expect(
			usersShown({ search: "", show: "toString", page: "2" }),
		).toStrictEqual({ search: undefined, show: undefined });
		expect(usersShown({ search: ["marie"], show: 1 })).toEqual({});
	});
});
