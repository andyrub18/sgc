// Claude Code's PostToolUse hook (.claude/settings.json): formats the file that Edit or Write just changed.
//
//   under web/            Biome formats it and sorts its imports, as `npm run check` expects. Not the linter's fixes:
//                         a "safe" one such as let → const breaks the next edit when that edit reassigns the variable.
//   a .cs file, backend/  `dotnet format whitespace` in folder mode, which reads .editorconfig as the solution does
//                         but doesn't load the projects: 2 s instead of 9.
//
// Other files are left as they are. It reads the hook's JSON on stdin and never blocks the edit. A file that doesn't parse yet,
// in the middle of a change, is left unformatted without a word: `npm run check` and the build report it.
// It complains (exit 1, shown to the user, not to Claude) only when a formatter is missing.
//
//   echo '{"tool_input":{"file_path":"/abs/path/web/src/App.tsx"}}' | node .claude/hooks/format-edited-file.mjs

import { spawnSync } from "node:child_process";
import { existsSync } from "node:fs";
import path from "node:path";

const root =
	process.env.CLAUDE_PROJECT_DIR || path.resolve(import.meta.dirname, "../..");

let input = "";
for await (const chunk of process.stdin) input += chunk;
const filePath = JSON.parse(input).tool_input?.file_path;
if (typeof filePath !== "string" || filePath === "") process.exit(0);

const file = path.resolve(root, filePath);
const [area] = path.relative(root, file).split(path.sep);

if (area === "web") {
	const biome = path.join(root, "web/node_modules/@biomejs/biome/bin/biome");
	if (!existsSync(biome))
		missing("Biome is not installed: run `npm ci --prefix web`.");
	// Biome's own includes (web/biome.json) decide which files it formats; it skips the others quietly.
	run(
		process.execPath,
		[
			biome,
			"check",
			"--write",
			"--linter-enabled=false",
			"--files-ignore-unknown=true",
			"--no-errors-on-unmatched",
			file,
		],
		path.join(root, "web"),
	);
} else if (area === "backend" && file.endsWith(".cs")) {
	const backend = path.join(root, "backend");
	run(
		"dotnet",
		[
			"format",
			"whitespace",
			backend,
			"--folder",
			"--include",
			path.relative(backend, file),
		],
		backend,
	);
}

/** Runs a formatter and keeps its output to itself: a status other than 0 means the file doesn't parse yet. */
function run(command, args, cwd) {
	const result = spawnSync(command, args, { cwd, encoding: "utf8" });
	if (result.error)
		missing(`${command} could not start: ${result.error.message}`);
}

function missing(message) {
	process.stderr.write(`Format hook: ${message}\n`);
	process.exit(1);
}
