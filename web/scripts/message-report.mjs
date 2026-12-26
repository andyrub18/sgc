// Writes dist/.vite/messages.json at each build: the messages in each JavaScript file, by their keys. Vite's manifest gives
// a page's files but not what is in them, and scripts/check-size.mjs checks which messages the landing page loads.

/** Where the report is, in dist/. The images leave dist/.vite out (Dockerfile). */
export const reportFile = ".vite/messages.json";

// Paraglide compiles each message to a module of its own, which exports it by its key. The file's name isn't the key:
// `notFound_desc` is in notfound_desc1.js.
const messageModule = /[\\/]src[\\/]paraglide[\\/]messages[\\/](?!_index\.js)/;

/**
 * The messages each chunk of a build holds.
 * @param {Record<string, { type: string, modules?: Record<string, { renderedExports: string[] }> }>} bundle
 * @returns {Record<string, string[]>} the chunks' file names, each with its messages' keys
 */
export function messagesByFile(bundle) {
	return Object.fromEntries(
		Object.entries(bundle).flatMap(([file, { type, modules = {} }]) =>
			type === "chunk"
				? [
						[
							file,
							Object.entries(modules)
								.filter(([id]) => messageModule.test(id))
								.flatMap(([, module]) => module.renderedExports)
								.sort(),
						],
					]
				: [],
		),
	);
}

/** @returns {import("vite").Plugin} */
export function messageReport() {
	return {
		name: "sgc:message-report",
		apply: "build",
		generateBundle(_, bundle) {
			this.emitFile({
				type: "asset",
				fileName: reportFile,
				source: JSON.stringify(messagesByFile(bundle), null, 2),
			});
		},
	};
}
