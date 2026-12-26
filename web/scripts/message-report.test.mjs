import { describe, expect, it } from "vitest";
import { messagesByFile } from "./message-report.mjs";

const module = (...renderedExports) => ({ renderedExports });

describe("messagesByFile", () => {
	it("lists each file's messages by their keys, which their modules' file names aren't", () => {
		const report = messagesByFile({
			"assets/index.js": {
				type: "chunk",
				modules: {
					"/sgc/web/src/main.tsx": module(),
					"/sgc/web/src/paraglide/runtime.js": module("getLocale"),
					"/sgc/web/src/paraglide/messages/notfound_title1.js":
						module("notFound_title"),
					"/sgc/web/src/paraglide/messages/c_save.js": module("c_save"),
				},
			},
			"assets/vendor.js": {
				type: "chunk",
				modules: { "/sgc/web/node_modules/react/index.js": module("use") },
			},
		});

		expect(report).toEqual({
			"assets/index.js": ["c_save", "notFound_title"],
			"assets/vendor.js": [],
		});
	});

	it("reads Windows paths", () => {
		const report = messagesByFile({
			"assets/index.js": {
				type: "chunk",
				modules: {
					"C:\\sgc\\web\\src\\paraglide\\messages\\c_save.js": module("c_save"),
				},
			},
		});

		expect(report).toEqual({ "assets/index.js": ["c_save"] });
	});

	it("leaves out the list of all messages, and the files that aren't JavaScript", () => {
		const report = messagesByFile({
			"assets/index.js": {
				type: "chunk",
				modules: {
					"/sgc/web/src/paraglide/messages.js": module("m"),
					"/sgc/web/src/paraglide/messages/_index.js": module("c_save"),
				},
			},
			"assets/index.css": { type: "asset" },
		});

		expect(report).toEqual({ "assets/index.js": [] });
	});
});
