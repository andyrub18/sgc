import {
	act,
	cleanup,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { type Permission, permissions } from "#/features/session/permissions";
import { currentUrl, renderApp } from "#/test/app";
import { itFollowsTheKeyboard } from "#/test/dialog";
import { json, problem, type SentRequest, stubFetch } from "#/test/fetch";
import { signedIn, unit } from "#/test/org-chart";
import fr from "../../../messages/fr.json";
import type { OrgUnit } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

/** The bank, where the user may change the units of `managed`, or all of them and the top level. */
function bank(managed?: string[]): OrgUnit[] {
	const at = (id: string, parentId: string | null, name: string, type = "") =>
		unit(id, parentId, name, {
			type,
			canManageStructure: managed?.includes(id) ?? true,
		});
	return [
		at("cap", "res", "Agence du Cap-Haïtien", "Agence"),
		at("pv", "res", "Agence de Pétion-Ville", "Agence"),
		at("dg", null, "Direction générale", "Direction"),
		at("gui", "pv", "Guichets", "Service"),
		at("res", "dg", "Réseau d'agences", "Direction"),
	];
}

type Served = {
	units?: OrgUnit[];
	canManageTopLevel?: boolean;
	/** The answer to a change, instead of making it. */
	refuse?: () => Response | undefined | Promise<undefined>;
	permissions?: Permission[];
};

/** The API with the org chart in memory: a change shows in the next answers. */
function serve({
	units: initial = bank(),
	canManageTopLevel = true,
	refuse = () => undefined,
	permissions: granted = [permissions.structureManage],
}: Served = {}) {
	let units = initial;
	const bodies: unknown[] = [];
	async function change({ method, path, request }: SentRequest) {
		const text = await request.text();
		const body = text === "" ? undefined : JSON.parse(text);
		bodies.push(body);
		const refused = await refuse();
		if (refused) return refused;

		const [, id = "new", action] =
			/units(?:\/([^/]+)(?:\/(\w+))?)?$/.exec(path) ?? [];
		if (method === "POST" && action === undefined) {
			units = [
				...units,
				unit(id, body.parentId, body.name, {
					code: body.code,
					type: body.type,
					canManageStructure: true,
				}),
			];
		} else if (action === "archive") {
			const archived = units.find((each) => each.id === id);
			units = units.filter((each) => each.id !== id);
			return json(200, { ...archived, status: "archived" });
		} else {
			units = units.map((each) =>
				each.id === id ? { ...each, ...body } : each,
			);
		}
		return json(
			200,
			units.find((each) => each.id === id),
		);
	}
	const sent = stubFetch((request) => {
		const { method, path } = request;
		if (path === "/bff/user") return json(200, signedIn(granted));
		if (method !== "GET") return change(request);
		if (path === "/api/v1/organization/units") {
			return json(200, { items: units, canManageTopLevel });
		}
		const found = units.find((each) => path.endsWith(`/units/${each.id}`));
		return found
			? json(200, { ...found, positions: [] })
			: problem(404, "organization.unit.not_found");
	});
	/** The changes sent, each with its body. */
	const changes = () =>
		sent
			.filter(({ method }) => method !== "GET")
			.map(({ method, path }, index) => [
				`${method} ${path.replace("/api/v1/organization", "")}`,
				bodies[index],
			]);
	/** How many times the page loaded the chart. */
	const loads = () =>
		sent.filter(
			({ method, path }) => method === "GET" && path.endsWith("/units"),
		).length;
	return { changes, loads };
}

// The first render compiles the route chunks, which can take longer than a query's default second.
const slow = { timeout: 5000 };
const unitHeading = (name: string) =>
	screen.findByRole("heading", { level: 2, name }, slow);
const button = (name: string) => screen.getByRole("button", { name });
const field = (name: string) => screen.getByLabelText<HTMLInputElement>(name);
const type = (name: string, value: string) =>
	fireEvent.change(field(name), { target: { value } });
/** What a screen reader reads after a field's name. */
const description = (element: HTMLElement) =>
	(element.getAttribute("aria-describedby") ?? "")
		.split(" ")
		.map((id) => document.getElementById(id)?.textContent);
const dialogClosed = () =>
	waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());

/** Opens the page, then the dialog of the button `name`, and waits for the form. As a click does in a browser, it focuses the button. */
async function open(path: string, heading: string, name: string) {
	renderApp(path);
	await unitHeading(heading);
	return press(name);
}
async function press(name: string) {
	const [opener] = screen.getAllByRole("button", { name });
	act(() => opener.focus());
	fireEvent.click(opener);
	await screen.findByRole("button", { name: fr.c_cancel }, slow);
	return opener;
}
const submit = (name: string) =>
	fireEvent.click(
		within(screen.getByRole("dialog")).getByRole("button", { name }),
	);

/** The names of the actions that show. */
const actions = () =>
	within(screen.getByRole("main"))
		.queryAllByRole("button")
		.map(({ textContent }) => textContent);
const everyAction = [
	fr.organization_addSubUnit,
	fr.c_edit,
	fr.organization_move,
	fr.c_archive,
];

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("the actions of the org chart", () => {
	it("show for whoever may do them all", async () => {
		serve();
		renderApp("/organization?unit=pv");
		await unitHeading("Agence de Pétion-Ville");

		expect(actions()).toEqual([fr.organization_addTopLevel, ...everyAction]);
	});

	it("don't show for whoever only reads it", async () => {
		serve({ units: bank([]), canManageTopLevel: false, permissions: [] });
		renderApp("/organization");
		await unitHeading(fr.organization_chart);
		expect(actions()).toEqual([]);

		fireEvent.click(
			screen.getByRole("treeitem", { name: "Direction générale" }),
		);
		await unitHeading("Direction générale");
		expect(actions()).toEqual([]);
	});

	it("show only on the units of the user's role", async () => {
		serve({ units: bank(["pv", "gui"]), canManageTopLevel: false });
		renderApp("/organization?unit=pv");
		await unitHeading("Agence de Pétion-Ville");
		// It would leave a unit that the user can't change.
		expect(actions()).toEqual([
			fr.organization_addSubUnit,
			fr.c_edit,
			fr.c_archive,
		]);

		const show = (name: string) =>
			fireEvent.click(screen.getByRole("treeitem", { name }));
		show("Agence du Cap-Haïtien");
		await unitHeading("Agence du Cap-Haïtien");
		expect(actions()).toEqual([]);

		// Nowhere to go but where it is.
		show("Guichets");
		await unitHeading("Guichets");
		expect(actions()).toEqual([
			fr.organization_addSubUnit,
			fr.c_edit,
			fr.c_archive,
		]);
	});

	it("don't show on an archived unit", async () => {
		stubFetch(({ path }) => {
			if (path === "/bff/user") return json(200, signedIn());
			if (path.endsWith("/units")) {
				return json(200, { items: bank(), canManageTopLevel: true });
			}
			return json(200, {
				...unit("old", "res", "Ancienne agence", { status: "archived" }),
				positions: [],
			});
		});
		renderApp("/organization?unit=old");

		await unitHeading("Ancienne agence");
		expect(actions()).toEqual([fr.organization_addTopLevel]);
	});
});

describe("creating a unit", () => {
	function fill(name = "Agence de Jacmel", code = " AG-JA ") {
		type(fr.organization_name, name);
		type(fr.organization_code, code);
		type(fr.organization_type, "Agence");
	}

	itFollowsTheKeyboard(async () => {
		serve();
		// Opened once, its form is there at once the next time.
		const opener = await open(
			"/organization?unit=res",
			"Réseau d'agences",
			fr.organization_addSubUnit,
		);
		submit(fr.c_cancel);
		await dialogClosed();
		return opener;
	});

	it("adds it under the unit that shows, then shows it", async () => {
		const { changes } = serve();
		await open(
			"/organization?unit=res",
			"Réseau d'agences",
			fr.organization_addSubUnit,
		);
		screen.getByRole("dialog", {
			name: fr.organization_addSubUnitTo.replace("{unit}", "Réseau d'agences"),
		});
		expect(document.activeElement).toBe(field(fr.organization_name));
		// The types in use, each once.
		expect(
			[...(field(fr.organization_type).list?.options ?? [])].map(
				({ value }) => value,
			),
		).toEqual(["Agence", "Direction", "Service"]);
		fill();
		submit(fr.c_add);

		const heading = await unitHeading("Agence de Jacmel");
		expect(changes()).toEqual([
			[
				"POST /units",
				{
					name: "Agence de Jacmel",
					code: "AG-JA",
					type: "Agence",
					parentId: "res",
				},
			],
		]);
		await dialogClosed();
		expect(currentUrl()).toBe("/organization?unit=new");
		expect(
			screen
				.getByRole("treeitem", { name: "Agence de Jacmel" })
				.getAttribute("aria-selected"),
		).toBe("true");
		// The button that opened it is gone, with its unit.
		await waitFor(() => expect(document.activeElement).toBe(heading));
	});

	it("adds one at the top level", async () => {
		const { changes } = serve();
		const opener = await open(
			"/organization",
			fr.organization_chart,
			fr.organization_addTopLevel,
		);
		fill("Conseil", "CA");
		submit(fr.c_add);

		await unitHeading("Conseil");
		expect(changes()[0][1]).toMatchObject({ parentId: null, code: "CA" });
		await dialogClosed();
		// To add another.
		expect(document.activeElement).toBe(opener);
	});

	it("adds the first one to an empty chart", async () => {
		serve({ units: [] });
		renderApp("/organization");
		await screen.findByText(fr.organization_emptyCreate, {}, slow);
		await press(fr.organization_addFirst);
		fill("Direction générale", "DG");
		submit(fr.c_add);

		const heading = await unitHeading("Direction générale");
		await waitFor(() => expect(document.activeElement).toBe(heading));
		screen.getByRole("treeitem", { name: "Direction générale" });
	});

	it("offers the import first, to whoever may do both, to an empty chart", async () => {
		serve({ units: [], permissions: [permissions.organizationImport] });
		renderApp("/organization");

		await screen.findByText(fr.organization_emptyImport, {}, slow);
		screen.getByRole("link", { name: fr.organization_import });
		button(fr.organization_addFirst);
	});

	it("says what's wrong with each field, and goes to the first one", async () => {
		const { changes } = serve();
		await open(
			"/organization?unit=res",
			"Réseau d'agences",
			fr.organization_addSubUnit,
		);
		// At once, but not that the others are missing.
		type(fr.organization_code, "RÉS");
		expect(description(field(fr.organization_code))).toEqual([
			fr.organization_codeHint,
			fr.err_validation_format,
		]);
		expect(screen.queryByText(fr.err_validation_required)).toBeNull();
		submit(fr.c_add);

		await waitFor(() =>
			expect(document.activeElement).toBe(field(fr.organization_name)),
		);
		expect(description(field(fr.organization_name))).toEqual([
			fr.err_validation_required,
		]);
		expect(description(field(fr.organization_type))).toEqual([
			fr.organization_typeHint,
			fr.err_validation_required,
		]);

		type(fr.organization_name, "Agence de Jacmel");
		expect(field(fr.organization_name).getAttribute("aria-invalid")).toBe(
			"false",
		);
		submit(fr.c_add);
		await waitFor(() =>
			expect(document.activeElement).toBe(field(fr.organization_code)),
		);
		expect(changes()).toEqual([]);
	});

	it("asks again for the same code, which may be free by then", async () => {
		let taken = true;
		const { changes } = serve({
			refuse: () =>
				taken ? problem(409, "organization.unit.code_taken") : undefined,
		});
		await open(
			"/organization?unit=res",
			"Réseau d'agences",
			fr.organization_addSubUnit,
		);
		fill();
		submit(fr.c_add);
		await screen.findByText(fr.err_organization_unit_code_taken);

		taken = false;
		await waitFor(() => submit(fr.c_add));
		await unitHeading("Agence de Jacmel");
		expect(changes()).toHaveLength(2);
	});

	it("says next to the code that it's taken, until it changes", async () => {
		let taken = true;
		const { changes } = serve({
			refuse: () =>
				taken ? problem(409, "organization.unit.code_taken") : undefined,
		});
		await open(
			"/organization?unit=res",
			"Réseau d'agences",
			fr.organization_addSubUnit,
		);
		fill();
		submit(fr.c_add);

		const code = field(fr.organization_code);
		await waitFor(() =>
			expect(description(code)).toContain(fr.err_organization_unit_code_taken),
		);
		await waitFor(() => expect(document.activeElement).toBe(code));
		// Once is enough.
		expect(screen.queryByRole("alert")).toBeNull();

		taken = false;
		type(fr.organization_code, "AG-JC");
		expect(description(code)).toEqual([fr.organization_codeHint]);
		submit(fr.c_add);
		await unitHeading("Agence de Jacmel");
		expect(changes()).toHaveLength(2);
	});

	it("shows the API's code of a field next to it", async () => {
		serve({
			refuse: () =>
				problem(400, "validation.failed", {
					errors: { name: ["validation.format"] },
				}),
		});
		await open(
			"/organization?unit=res",
			"Réseau d'agences",
			fr.organization_addSubUnit,
		);
		fill();
		submit(fr.c_add);

		await waitFor(() =>
			expect(description(field(fr.organization_name))).toEqual([
				fr.err_validation_format,
			]),
		);
	});

	it("says why the API refused the unit, and loads the chart again", async () => {
		const { loads } = serve({
			refuse: () => problem(409, "organization.unit.parent_archived"),
		});
		await open(
			"/organization?unit=res",
			"Réseau d'agences",
			fr.organization_addSubUnit,
		);
		expect(loads()).toBe(1);
		fill();
		const add = within(screen.getByRole("dialog")).getByRole("button", {
			name: fr.c_add,
		});
		act(() => add.focus());
		fireEvent.click(add);
		// Not twice.
		expect(add.hasAttribute("disabled")).toBe(true);
		expect(add.textContent).toBe(fr.c_saving);
		// A browser takes the focus from a disabled button. jsdom doesn't, and only gives it up from another field.
		act(() => {
			field(fr.organization_name).focus();
			field(fr.organization_name).blur();
		});
		expect(document.activeElement).toBe(document.body);

		const alert = await screen.findByRole("alert");
		expect(alert.textContent).toBe(fr.err_organization_unit_parent_archived);
		expect(field(fr.organization_name).value).toBe("Agence de Jacmel");
		await waitFor(() => expect(add.hasAttribute("disabled")).toBe(false));
		expect(document.activeElement).toBe(add);
		await waitFor(() => expect(loads()).toBe(2));
	});

	it("doesn't leave the unit for one saved after its dialog was closed", async () => {
		let answer = () => {};
		const answered = new Promise<undefined>((resolve) => {
			answer = () => resolve(undefined);
		});
		const { changes } = serve({ refuse: () => answered });
		await open(
			"/organization?unit=res",
			"Réseau d'agences",
			fr.organization_addSubUnit,
		);
		fill();
		submit(fr.c_add);
		await waitFor(() => expect(changes()[0][1]).toBeDefined());
		submit(fr.c_cancel);
		await dialogClosed();
		answer();

		// The chart still gets it.
		await screen.findByRole("treeitem", { name: "Agence de Jacmel" });
		expect(currentUrl()).toBe("/organization?unit=res");
	});
});

describe("editing a unit", () => {
	it("changes its name, code and type", async () => {
		const { changes } = serve();
		const opener = await open("/organization?unit=gui", "Guichets", fr.c_edit);
		screen.getByRole("dialog", {
			name: fr.organization_editUnit.replace("{unit}", "Guichets"),
		});
		expect(
			[fr.organization_name, fr.organization_code, fr.organization_type].map(
				(name) => field(name).value,
			),
		).toEqual(["Guichets", "GUI", "Service"]);

		type(fr.organization_name, "Caisses");
		submit(fr.c_save);

		await unitHeading("Caisses");
		await dialogClosed();
		expect(changes()).toEqual([
			["PUT /units/gui", { name: "Caisses", code: "GUI", type: "Service" }],
		]);
		screen.getByRole("treeitem", { name: "Caisses" });
		expect(currentUrl()).toBe("/organization?unit=gui");
		expect(document.activeElement).toBe(opener);
	});

	it("closes with the browser's Back, which leaves the unit", async () => {
		serve();
		renderApp("/organization?unit=res");
		await unitHeading("Réseau d'agences");
		fireEvent.click(screen.getByRole("treeitem", { name: "Guichets" }));
		await unitHeading("Guichets");
		await press(fr.c_edit);

		act(() => window.history.back());

		const heading = await unitHeading("Réseau d'agences");
		await dialogClosed();
		await waitFor(() => expect(document.activeElement).toBe(heading));
	});
});

describe("moving a unit", () => {
	const parent = () =>
		screen.getByRole("combobox", { name: fr.organization_moveTo });
	async function choose(name: string) {
		fireEvent.click(parent());
		fireEvent.click(
			await screen.findByRole("option", { name: new RegExp(`^${name}`) }),
		);
	}

	it("moves it under one of the units where it can go", async () => {
		const { changes } = serve();
		await open("/organization?unit=gui", "Guichets", fr.organization_move);
		screen.getByRole("dialog", {
			name: fr.organization_moveUnit.replace("{unit}", "Guichets"),
		});
		fireEvent.click(parent());
		await waitFor(() =>
			expect(
				screen
					.getAllByRole("option")
					.map(({ firstChild }) => firstChild?.textContent),
			).toEqual([
				fr.organization_topLevel,
				"Agence du Cap-Haïtien",
				"Direction générale",
				"Réseau d'agences",
			]),
		);
		await choose("Agence du Cap-Haïtien");
		submit(fr.organization_move);

		await dialogClosed();
		expect(changes()).toEqual([["POST /units/gui/move", { parentId: "cap" }]]);
		const names = screen
			.getAllByRole("treeitem")
			.map(({ textContent }) => textContent);
		expect(names.indexOf("Guichets")).toBe(
			names.indexOf("Agence du Cap-Haïtien") + 1,
		);
		expect(currentUrl()).toBe("/organization?unit=gui");
	});

	it("moves it to the top level", async () => {
		const { changes } = serve();
		await open("/organization?unit=gui", "Guichets", fr.organization_move);
		await choose(fr.organization_topLevel);
		submit(fr.organization_move);

		await dialogClosed();
		expect(changes()).toEqual([["POST /units/gui/move", { parentId: null }]]);
		expect(
			screen
				.getByRole("treeitem", { name: "Guichets" })
				.getAttribute("aria-level"),
		).toBe("1");
	});

	it("asks for the new parent", async () => {
		const { changes } = serve();
		await open("/organization?unit=gui", "Guichets", fr.organization_move);
		submit(fr.organization_move);

		await waitFor(() =>
			expect(description(parent())).toEqual([
				fr.organization_moveToHint,
				fr.err_validation_required,
			]),
		);
		expect(document.activeElement).toBe(parent());
		expect(changes()).toEqual([]);

		await choose("Agence du Cap-Haïtien");
		expect(description(parent())).toEqual([fr.organization_moveToHint]);
	});

	it.each([
		["organization.unit.too_deep", fr.err_organization_unit_too_deep],
		[
			"organization.unit.parent_archived",
			fr.err_organization_unit_parent_archived,
		],
		[
			"organization.unit.parent_not_found",
			fr.err_organization_unit_parent_not_found,
		],
		[
			"organization.unit.move_into_own_subtree",
			fr.err_organization_unit_move_into_own_subtree,
		],
	])("says next to the new parent why it was refused: %s", async (code, message) => {
		serve({ refuse: () => problem(409, code) });
		await open("/organization?unit=gui", "Guichets", fr.organization_move);
		await choose("Agence du Cap-Haïtien");
		submit(fr.organization_move);

		await waitFor(() => expect(description(parent())).toContain(message));
		expect(screen.queryByRole("alert")).toBeNull();
	});

	it("shows a refusal about the unit itself apart", async () => {
		serve({ refuse: () => problem(403, "authorization.permission_missing") });
		await open("/organization?unit=gui", "Guichets", fr.organization_move);
		await choose("Agence du Cap-Haïtien");
		submit(fr.organization_move);

		expect((await screen.findByRole("alert")).textContent).toBe(
			fr.err_authorization_permission_missing,
		);
	});
});

describe("archiving a unit", () => {
	it("says that it's final, then archives it and shows its parent", async () => {
		const { changes } = serve();
		await open("/organization?unit=gui", "Guichets", fr.c_archive);
		const dialog = screen.getByRole("dialog", {
			name: fr.organization_archiveUnit.replace("{unit}", "Guichets"),
		});
		expect(description(dialog)).toEqual([fr.organization_archiveFinal]);
		// Enter alone doesn't archive.
		expect(document.activeElement?.textContent).toBe(fr.c_cancel);
		submit(fr.c_archive);

		const heading = await unitHeading("Agence de Pétion-Ville");
		await dialogClosed();
		expect(changes()).toEqual([["POST /units/gui/archive", undefined]]);
		expect(currentUrl()).toBe("/organization?unit=pv");
		expect(screen.queryByRole("treeitem", { name: "Guichets" })).toBeNull();
		await waitFor(() => expect(document.activeElement).toBe(heading));
	});

	it("shows the whole chart after a unit of the top level", async () => {
		const old = unit("old", null, "Ancienne direction", {
			canManageStructure: true,
		});
		serve({ units: [...bank(), old] });
		await open("/organization?unit=old", "Ancienne direction", fr.c_archive);
		submit(fr.c_archive);

		const heading = await unitHeading(fr.organization_chart);
		expect(currentUrl()).toBe("/organization");
		await waitFor(() => expect(document.activeElement).toBe(heading));
	});

	it("does nothing when the user cancels", async () => {
		const { changes } = serve();
		const opener = await open(
			"/organization?unit=gui",
			"Guichets",
			fr.c_archive,
		);
		submit(fr.c_cancel);

		await dialogClosed();
		expect(document.activeElement).toBe(opener);
		expect(changes()).toEqual([]);
	});

	it.each([
		["organization.unit.not_empty", fr.err_organization_unit_not_empty],
		["organization.unit.has_positions", fr.err_organization_unit_has_positions],
	])("says what to do first: %s", async (code, message) => {
		serve({ refuse: () => problem(409, code) });
		await open("/organization?unit=pv", "Agence de Pétion-Ville", fr.c_archive);
		submit(fr.c_archive);

		expect((await screen.findByRole("alert")).textContent).toBe(message);
		expect(currentUrl()).toBe("/organization?unit=pv");
		screen.getByRole("treeitem", { name: "Agence de Pétion-Ville" });
	});
});
