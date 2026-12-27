import { describe, expect, it } from "vitest";
import fr from "../messages/fr.json";
import {
	foreignMessages,
	landingMessages,
	loadedTooEarly,
	measure,
	pageFiles,
	unmeasuredRoutes,
} from "./check-size.mjs";

// Shaped like Vite's manifest: the landing route imports a shared chunk that the entry imports too,
// and the dashboard's layout imports the entry back.
const manifest = {
	"index.html": {
		file: "assets/index.js",
		imports: ["_shared.js"],
		css: ["assets/index.css"],
	},
	"_shared.js": { file: "assets/shared.js", imports: ["_deep.js"] },
	"_deep.js": { file: "assets/deep.js" },
	"_icons.js": { file: "assets/icons.js" },
	"src/routes/index.tsx?tsr-split=component": {
		file: "assets/landing.js",
		imports: ["_shared.js"],
	},
	"src/routes/_main.tsx?tsr-split=component": {
		file: "assets/main.js",
		imports: ["index.html", "_icons.js"],
		css: ["assets/main.css"],
	},
	"src/routes/_main/dashboard.tsx?tsr-split=component": {
		file: "assets/dashboard.js",
	},
};

const sizes = {
	"assets/index.js": 100,
	"assets/shared.js": 30,
	"assets/deep.js": 5,
	"assets/icons.js": 7,
	"assets/landing.js": 10,
	"assets/main.js": 20,
	"assets/dashboard.js": 3,
	"assets/index.css": 6,
	"assets/main.css": 2,
};
const sizeOf = (file) => sizes[file];

describe("pageFiles", () => {
	it("counts a file once, however many chunks import it", () => {
		const { js } = pageFiles(manifest, ["src/routes/index.tsx"]);
		expect(js.sort()).toEqual([
			"assets/deep.js",
			"assets/index.js",
			"assets/landing.js",
			"assets/shared.js",
		]);
	});

	it("follows the imports of every route of the page, and their CSS", () => {
		const files = pageFiles(manifest, [
			"src/routes/_main.tsx",
			"src/routes/_main/dashboard.tsx",
		]);
		expect(files.js).toContain("assets/icons.js");
		expect(files.js).toContain("assets/dashboard.js");
		expect(files.js).not.toContain("assets/landing.js");
		expect(files.css.sort()).toEqual(["assets/index.css", "assets/main.css"]);
	});

	it("stops at import cycles between chunks", () => {
		const cyclic = {
			"index.html": { file: "assets/index.js", imports: ["_a.js"] },
			"_a.js": { file: "assets/a.js", imports: ["_b.js"] },
			"_b.js": { file: "assets/b.js", imports: ["_a.js"] },
			"src/routes/index.tsx?tsr-split=component": { file: "assets/landing.js" },
		};
		const { js } = pageFiles(cyclic, ["src/routes/index.tsx"]);
		expect(js.sort()).toEqual([
			"assets/a.js",
			"assets/b.js",
			"assets/index.js",
			"assets/landing.js",
		]);
	});

	it("fails when a route isn't in the manifest, so a renamed route can't skip the check", () => {
		expect(() => pageFiles(manifest, ["src/routes/renamed.tsx"])).toThrow(
			"src/routes/renamed.tsx",
		);
	});
});

describe("measure", () => {
	const pages = { landing: ["src/routes/index.tsx"] };

	it("adds up a page's gzip sizes", () => {
		const [js, css] = measure(manifest, pages, sizeOf, { js: 200, css: 10 });
		expect(js).toMatchObject({
			page: "landing",
			kind: "js",
			total: 145,
			over: false,
		});
		expect(css).toMatchObject({ kind: "css", total: 6, over: false });
	});

	it("flags a page over its limit and lists its files, largest first", () => {
		const [js] = measure(manifest, pages, sizeOf, { js: 144, css: 10 });
		expect(js.over).toBe(true);
		expect(js.files.map((f) => f.file)).toEqual([
			"assets/index.js",
			"assets/shared.js",
			"assets/landing.js",
			"assets/deep.js",
		]);
	});

	it("accepts a page exactly at its limit", () => {
		const [js] = measure(manifest, pages, sizeOf, { js: 145, css: 10 });
		expect(js.over).toBe(false);
	});
});

describe("foreignMessages", () => {
	const messages = {
		"assets/index.js": ["notFound_title"],
		"assets/landing.js": ["login_title", "err_unknown"],
		"assets/errors.js": ["err_access_role_not_found", "audit_caption"],
	};

	it("accepts a page that loads only its own messages", () => {
		const files = ["assets/index.js", "assets/landing.js", "assets/vendor.js"];
		expect(foreignMessages(messages, files, landingMessages)).toEqual([]);
	});

	it("lists the messages of other pages, wherever the page's files hold them", () => {
		const files = ["assets/index.js", "assets/landing.js", "assets/errors.js"];
		expect(foreignMessages(messages, files, landingMessages)).toEqual([
			"audit_caption",
			"err_access_role_not_found",
		]);
	});

	it("fails when it finds no message, so a report that stopped working can't pass", () => {
		expect(() =>
			foreignMessages({}, ["assets/index.js"], landingMessages),
		).toThrow("no message at all");
	});

	it("allows no start of a key that no message has", () => {
		const unused = landingMessages.filter(
			(start) => !Object.keys(fr).some((key) => key.startsWith(start)),
		);
		expect(unused).toEqual([]);
	});
});

describe("unmeasuredRoutes", () => {
	const routes = {
		"index.html": {},
		"src/routes/index.tsx?tsr-split=component": {},
		"src/routes/_main.tsx?tsr-split=component": {},
		"src/routes/_main/users/index.tsx?tsr-split=component": {},
		"src/routes/_main/users/index.tsx?tsr-split=errorComponent": {},
		"src/routes/_main/settings.tsx?tsr-split=component": {},
	};
	const users = ["src/routes/_main.tsx", "src/routes/_main/users/index.tsx"];
	const settings = "src/routes/_main/settings.tsx";

	it("accepts the shell's pages that are measured, or known to be over", () => {
		expect(unmeasuredRoutes(routes, { users }, [settings])).toEqual([]);
	});

	it("names each page that nobody measures, once", () => {
		expect(unmeasuredRoutes(routes, {}, [settings])).toEqual([
			"src/routes/_main/users/index.tsx",
		]);
	});
});

describe("loadedTooEarly", () => {
	const pages = { landing: ["src/routes/index.tsx"] };
	const later = ["src/api/messages.ts"];

	it("accepts a module that has its own file, which no page loads", () => {
		const built = {
			...manifest,
			"src/api/messages.ts": { file: "assets/messages.js" },
		};
		expect(loadedTooEarly(built, pages, later)).toEqual([]);
	});

	it("names a module whose file a page loads", () => {
		const built = {
			...manifest,
			"src/api/messages.ts": { file: "assets/shared.js" },
		};
		expect(loadedTooEarly(built, pages, later)).toEqual(later);
	});

	it("names a module that the build put in another's file", () => {
		expect(loadedTooEarly(manifest, pages, later)).toEqual(later);
	});
});
