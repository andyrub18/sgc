// Every user-facing string comes from `messages/*.json`, in all three languages (`CLAUDE.md` rule 6, Phase 0 task G8).
import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import ts from "typescript";
import { describe, expect, it } from "vitest";
import en from "../messages/en.json";
import fr from "../messages/fr.json";
import ht from "../messages/ht.json";

const files: Record<string, Record<string, string>> = { fr, ht, en };
const messages = (locale: string) =>
	Object.entries(files[locale]).filter(([key]) => key !== "$schema");

const placeholders = (message: string) =>
	[...message.matchAll(/\{(\w+)\}/g)].map(([, name]) => name).sort();

// Not `new URL(…, import.meta.url)`: Vite turns that into the URL it serves the file at.
const src = path.dirname(fileURLToPath(import.meta.url));
const sources = readdirSync(src, { recursive: true, encoding: "utf8" })
	.filter(
		(file) =>
			/\.tsx?$/.test(file) &&
			!file.endsWith(".d.ts") &&
			!file.includes(".test.") &&
			!file.startsWith("paraglide") &&
			!file.startsWith(`test${path.sep}`),
	)
	.map((file) => ({
		file,
		source: readFileSync(path.join(src, file), "utf8"),
	}));

describe("the message files", () => {
	it.each([
		"ht",
		"en",
	])("%s has the same keys as French, the source language", (locale) => {
		expect(messages(locale).map(([key]) => key)).toEqual(
			messages("fr").map(([key]) => key),
		);
	});

	it.each([
		"ht",
		"en",
	])("%s has the same placeholders as French in each message", (locale) => {
		const different = messages(locale)
			.filter(
				([key, message]) =>
					placeholders(message).join() !== placeholders(files.fr[key]).join(),
			)
			.map(([key]) => key);
		expect(different).toEqual([]);
	});

	it.each(
		Object.keys(files),
	)("has no empty message, nor one with spaces at its ends, in %s", (locale) => {
		const blank = messages(locale)
			.filter(
				([, message]) => message.trim() === "" || message !== message.trim(),
			)
			.map(([key]) => key);
		expect(blank).toEqual([]);
	});

	it("has no message the app doesn't show: each key is used as m.<key>", () => {
		expect(sources.length).toBeGreaterThan(40);
		const code = sources.map(({ source }) => source).join("\n");
		const unused = messages("fr")
			.map(([key]) => key)
			.filter((key) => !new RegExp(`\\bm\\.${key}\\b`).test(code));
		expect(unused).toEqual([]);
	});
});

const parse = (file: string, source: string) =>
	ts.createSourceFile(
		file,
		source,
		ts.ScriptTarget.Latest,
		true,
		file.endsWith(".tsx") ? ts.ScriptKind.TSX : ts.ScriptKind.TS,
	);

const lineOf = (tree: ts.SourceFile, node: ts.Node) =>
	tree.getLineAndCharacterOfPosition(node.getStart(tree)).line + 1;

/**
 * The uses of the messages other than `m.<key>`. The build puts a message in the files that name it. Where the key isn't written,
 * as in `m[key]` or with `m` passed on, it can't tell which message is meant: every message loads, with the landing page too.
 */
function unnamedMessages(file: string, source: string): string[] {
	const tree = parse(file, source);
	const found: string[] = [];
	const report = (node: ts.Node) =>
		found.push(`${file}:${lineOf(tree, node)}: ${node.getText(tree)}`);
	let imported = false;

	const isMessagesPath = (node: ts.Node | undefined) =>
		node !== undefined &&
		ts.isStringLiteralLike(node) &&
		/(^|\/)paraglide\/messages(\/|\.js$|$)/.test(node.text);

	const visit = (node: ts.Node) => {
		if (ts.isImportDeclaration(node)) {
			if (!isMessagesPath(node.moduleSpecifier)) return;
			// One way to import them, so that the checks of this file see every use.
			if (node.getText(tree) === 'import { m } from "#/paraglide/messages";') {
				imported = true;
			} else {
				report(node);
			}
			return;
		}
		if (
			(ts.isExportDeclaration(node) && isMessagesPath(node.moduleSpecifier)) ||
			(ts.isCallExpression(node) &&
				node.expression.kind === ts.SyntaxKind.ImportKeyword &&
				isMessagesPath(node.arguments[0]))
		) {
			report(node);
			return;
		}
		if (imported && ts.isIdentifier(node) && node.text === "m") {
			const { parent } = node;
			const namesKey =
				ts.isPropertyAccessExpression(parent) && parent.expression === node;
			// `x.m` and `{ m: 1 }` name a property, not the messages.
			const isPropertyName =
				(ts.isPropertyAccessExpression(parent) ||
					ts.isPropertyAssignment(parent)) &&
				parent.name === node;
			if (!namesKey && !isPropertyName) report(parent);
		}
		ts.forEachChild(node, visit);
	};
	visit(tree);
	return found;
}

describe("the messages in code", () => {
	it("are named where they're used, as m.<key>", () => {
		const unnamed = sources.flatMap(({ file, source }) =>
			unnamedMessages(file, source),
		);
		expect(unnamed).toEqual([]);
	});

	const withImport = (code: string) =>
		`import { m } from "#/paraglide/messages";\n${code}`;

	it.each([
		["a key that isn't written", withImport("const x = m[key]();")],
		["a key written as text", withImport('const x = m["c_save"]();')],
		["m given to a function", withImport("show(m);")],
		["m under another name", withImport("const all = m;")],
		["a message taken out of m", withImport("const { c_save } = m;")],
		["m in an object", withImport("const x = { m };")],
		[
			"another name in the import",
			'import { m as t } from "#/paraglide/messages";',
		],
		[
			"a message imported by name",
			'import { c_save } from "#/paraglide/messages";',
		],
		["the whole module", 'import * as m from "#/paraglide/messages";'],
		["another path", 'import { m } from "../paraglide/messages.js";'],
		[
			"a message's own module",
			'import { c_save } from "#/paraglide/messages/c_save";',
		],
		["a lazy import", 'const x = import("#/paraglide/messages");'],
		["messages passed on", 'export { m } from "#/paraglide/messages";'],
	])("would find %s", (_, code) => {
		expect(unnamedMessages("example.ts", code)).toHaveLength(1);
	});

	it.each([
		["a message shown", withImport("const x = m.c_save();")],
		["a message kept for later", withImport("const x = { a: m.c_save };")],
		["a property named m", withImport("const x = { m: size.m };")],
		["another m, without the messages", "const x = list.map((m) => m[0]);"],
		["the runtime", 'import { getLocale } from "#/paraglide/runtime";'],
	])("lets %s through", (_, code) => {
		expect(unnamedMessages("example.ts", code)).toEqual([]);
	});
});

// The attributes that a user sees, or that a screen reader reads.
const textAttributes = new Set([
	"aria-label",
	"aria-description",
	"aria-placeholder",
	"aria-roledescription",
	"aria-valuetext",
	"title",
	"placeholder",
	"alt",
	"label",
]);

// Text that is the same in every language: the product's name, and its logo's letter.
const sameInEveryLanguage = new Set(["SGC", "S"]);

const hasLetters = (text: string) => /\p{L}/u.test(text);

/** The user-facing text written in a component instead of coming from a message. */
function hardcodedText(file: string, source: string): string[] {
	const tree = parse(file, source);
	const found: string[] = [];
	const report = (node: ts.Node, text: string) => {
		found.push(`${file}:${lineOf(tree, node)}: ${JSON.stringify(text)}`);
	};
	const isText = (node: ts.Node | undefined): node is ts.StringLiteralLike =>
		node !== undefined &&
		(ts.isStringLiteral(node) || ts.isNoSubstitutionTemplateLiteral(node)) &&
		hasLetters(node.text) &&
		!sameInEveryLanguage.has(node.text.trim());
	const visit = (node: ts.Node) => {
		if (ts.isJsxText(node)) {
			const text = node.text.trim();
			if (hasLetters(text) && !sameInEveryLanguage.has(text)) {
				report(node, text);
			}
		} else if (
			ts.isJsxAttribute(node) &&
			textAttributes.has(node.name.getText(tree))
		) {
			const value = node.initializer;
			const literal =
				value && ts.isJsxExpression(value) ? value.expression : value;
			if (isText(literal)) report(node, literal.text);
		} else if (
			ts.isJsxExpression(node) &&
			node.parent !== undefined &&
			(ts.isJsxElement(node.parent) || ts.isJsxFragment(node.parent)) &&
			(isText(node.expression) ||
				(node.expression !== undefined &&
					ts.isTemplateExpression(node.expression) &&
					hasLetters(
						node.expression.getText(tree).replace(/\$\{[^}]*\}/g, ""),
					)))
		) {
			// `{"Save"}` or `{`Page ${n}`}` as an element's child.
			report(node, node.getText(tree));
		}
		ts.forEachChild(node, visit);
	};
	visit(tree);
	return found;
}

describe("components", () => {
	it("write no user-facing text of their own: it comes from m.<key>()", () => {
		const hardcoded = sources
			.filter(({ file }) => file.endsWith(".tsx"))
			.flatMap(({ file, source }) => hardcodedText(file, source));
		expect(hardcoded).toEqual([]);
	});

	it.each([
		["text", "<p>Enregistrer</p>"],
		["an attribute", '<button aria-label="Fermer" />'],
		["an attribute's expression", "<input placeholder={'Rechercher'} />"],
		["a string as a child", '<p>{"Aucun résultat"}</p>'],
		// biome-ignore lint/suspicious/noTemplateCurlyInString: JSX source, which the test reads as text.
		["a template as a child", "<p>{`Page ${page}`}</p>"],
	])("would find %s", (_, jsx) => {
		expect(hardcodedText("Example.tsx", `const x = ${jsx};`)).toHaveLength(1);
	});

	it.each([
		["a message", "<p>{m.c_save()}</p>"],
		["a value", "<p title={user.email}>{user.displayName}</p>"],
		["the product's name", "<span>SGC</span>"],
		["a class name", '<p className="text-muted">{m.c_save()}</p>'],
		["punctuation", "<p>{a} · {b}</p>"],
	])("lets %s through", (_, jsx) => {
		expect(hardcodedText("Example.tsx", `const x = ${jsx};`)).toEqual([]);
	});
});
