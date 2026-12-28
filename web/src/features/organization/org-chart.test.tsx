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
import { json, problem, stubFetch } from "#/test/fetch";
import { signedIn, unit } from "#/test/org-chart";
import fr from "../../../messages/fr.json";
import type { OrgUnit, OrgUnitDetails, UnitPosition } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const bank = [
	unit("pv", "res", "Agence de Pétion-Ville", {
		type: "Agence",
		head: { id: "dir", code: "PV-DIR", title: "Directrice d'agence" },
		positionCount: 3,
		vacantPositionCount: 1,
	}),
	unit("dg", null, "Direction générale", { vacantPositionCount: 1200 }),
	unit("res", "dg", "Réseau d'agences"),
];

const holder = (
	displayName: string,
	rest: { kind?: "primary" | "acting"; isDeactivated?: boolean } = {},
) => ({
	assignmentId: `a-${displayName}`,
	user: {
		id: `u-${displayName}`,
		displayName,
		isDeactivated: rest.isDeactivated ?? false,
	},
	kind: rest.kind ?? "primary",
	startsAt: "2026-12-01T05:00:00Z",
	endsAt: null,
});

const position = (
	id: string,
	title: string,
	holders: UnitPosition["holders"] = [],
): UnitPosition => ({
	id,
	code: `PV-${id.toUpperCase()}`,
	title,
	reportsTo: null,
	status: "active",
	holders,
});

const petionVille = [
	position("cai", "Caissier", [
		holder("Jean Pierre"),
		holder("Rose Désir", { kind: "acting" }),
		holder("Paul Louis", { isDeactivated: true }),
	]),
	position("dir", "Directrice d'agence", [holder("Marie Joseph")]),
	position("gui", "Guichetier"),
];

type Served = {
	units?: OrgUnit[];
	/** The answer for a unit's details: by default its own, with Pétion-Ville's positions. */
	details?: (id: string) => Response | Promise<Response>;
	permissions?: Permission[];
};

function serve({
	units = bank,
	details = (id) => {
		const found = units.find((each) => each.id === id);
		if (!found) return problem(404, "organization.unit.not_found");
		return json(200, {
			...found,
			positions: id === "pv" ? petionVille : [],
		} satisfies OrgUnitDetails & Partial<OrgUnit>);
	},
	permissions: granted = [],
}: Served = {}) {
	return stubFetch(({ path }) => {
		if (path === "/bff/user") {
			return json(200, signedIn(granted));
		}
		if (path === "/api/v1/organization/units") {
			return json(200, { items: units, canManageTopLevel: false });
		}
		const id = /^\/api\/v1\/organization\/units\/([^/?]+)$/.exec(path)?.[1];
		return id ? details(id) : problem(404, "http.not_found");
	});
}

// The first render compiles the route chunks, which can take longer than a query's default second.
const slow = { timeout: 5000 };
const tree = () =>
	screen.findByRole("tree", { name: fr.organization_chart }, slow);
const row = (name: string) =>
	screen.getByRole("treeitem", { name: new RegExp(`^${name}`) });
const unitHeading = (name: string) =>
	screen.findByRole("heading", { level: 2, name }, slow);
const positionsList = async () =>
	(
		await screen.findByRole("region", { name: fr.organization_positions }, slow)
	).querySelector("ul") as HTMLElement;
/** The texts of the unit's positions, one by position. */
const positionTexts = async () =>
	[...(await positionsList()).children].map((item) => item.textContent);
const linkNames = (within_: HTMLElement) =>
	within(within_)
		.queryAllByRole("link")
		.map((link) => link.textContent);

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("the org chart", () => {
	it("shows the tree, with how many positions of each unit are vacant", async () => {
		const sent = serve();
		renderApp("/organization");

		const items = within(await tree()).getAllByRole("treeitem");
		expect(items.map((item) => item.textContent)).toEqual([
			// Intl puts a narrow no-break space between the thousands.
			"Direction généraleVacants : 1\u202f200",
			"Réseau d'agences",
			"Agence de Pétion-VilleVacants : 1",
		]);
		screen.getByText(fr.organization_choose);
		expect(sent.map(({ path }) => path)).toEqual([
			"/bff/user",
			"/api/v1/organization/units",
		]);
	});

	it("shows the unit chosen in the tree, and keeps it in the address", async () => {
		serve();
		renderApp("/organization");
		await tree();

		act(() => row("Agence de Pétion-Ville").focus());
		fireEvent.click(row("Agence de Pétion-Ville"));

		await unitHeading("Agence de Pétion-Ville");
		expect(currentUrl()).toBe("/organization?unit=pv");
		screen.getByText("PV");
		expect(row("Agence de Pétion-Ville").getAttribute("aria-selected")).toBe(
			"true",
		);
		// The keyboard stays in the tree.
		expect(document.activeElement).toBe(row("Agence de Pétion-Ville"));
		await positionsList();
	});

	it("shows the unit of the address, and goes back to the one before", async () => {
		serve();
		renderApp("/organization?unit=res");
		await unitHeading("Réseau d'agences");
		await screen.findByText(fr.organization_noPositions);

		fireEvent.click(row("Agence de Pétion-Ville"));
		await unitHeading("Agence de Pétion-Ville");
		expect(await positionTexts()).toHaveLength(3);
		act(() => window.history.back());

		await unitHeading("Réseau d'agences");
		screen.getByText(fr.organization_noPositions);
		expect(currentUrl()).toBe("/organization?unit=res");
		expect(row("Réseau d'agences").getAttribute("aria-selected")).toBe("true");
	});

	it("marks the head, the vacant positions, and the acting and deactivated holders", async () => {
		serve();
		renderApp("/organization?unit=pv");
		await unitHeading("Agence de Pétion-Ville");

		const list = await positionsList();
		const texts = [...list.children].map((item) => item.textContent);
		expect(texts).toEqual([
			`CaissierPV-CAIJPJean PierreRDRose Désir${fr.organization_acting}PLPaul Louis${fr.organization_deactivated}`,
			`Directrice d'agencePV-DIR${fr.organization_head}MJMarie Joseph`,
			`GuichetierPV-GUI${fr.organization_vacant}`,
		]);
		// The initials repeat the name, so a screen reader skips them.
		expect(
			within(list).getByText("JP").closest('[aria-hidden="true"]'),
		).not.toBeNull();
		const head = screen.getByText(fr.organization_head, { selector: "dt" });
		expect(head.nextElementSibling?.textContent).toBe("Directrice d'agence");
	});

	it("says that a unit has no head and no position", async () => {
		serve();
		renderApp("/organization?unit=res");

		await screen.findByText(fr.organization_noPositions, {}, slow);
		screen.getByText(fr.organization_none);
	});

	it("shows what the tree knows of a unit while its positions load", async () => {
		serve({ details: () => new Promise(() => {}) });
		renderApp("/organization?unit=pv");

		await unitHeading("Agence de Pétion-Ville");
		screen.getByText("Directrice d'agence");
		expect(screen.queryByText(fr.organization_positions)).toBeNull();
		expect(screen.queryByText(fr.organization_noPositions)).toBeNull();
	});

	it("says why a unit's positions don't show, and loads them again", async () => {
		let refused = true;
		serve({
			details: () =>
				refused
					? problem(403, "http.forbidden")
					: json(200, { ...bank[0], positions: petionVille }),
		});
		renderApp("/organization?unit=pv");

		const alert = await screen.findByRole("alert", {}, slow);
		// The tree, and the unit's name, still show.
		await tree();
		await unitHeading("Agence de Pétion-Ville");

		refused = false;
		fireEvent.click(within(alert).getByRole("button", { name: fr.c_retry }));
		expect(await positionTexts()).toHaveLength(3);
		expect(screen.queryByRole("alert")).toBeNull();
	});

	it("says that the unit of an old link doesn't exist, next to the tree", async () => {
		serve();
		renderApp("/organization?unit=gone");

		const alert = await screen.findByRole("alert", {}, slow);
		within(alert).getByText(fr.err_organization_unit_not_found);
		await tree();
		fireEvent.click(
			within(
				screen.getByRole("navigation", { name: fr.organization_path }),
			).getByRole("link", { name: fr.organization_chart }),
		);
		await screen.findByText(fr.organization_choose);
	});

	it("shows an archived unit, which the tree leaves out, and says so", async () => {
		serve({
			details: () =>
				json(200, {
					...unit("old", "res", "Ancienne agence", { status: "archived" }),
					positions: [],
				}),
		});
		renderApp("/organization?unit=old");

		await unitHeading("Ancienne agence");
		screen.getByText(fr.organization_archived);
		expect(
			linkNames(screen.getByRole("navigation", { name: fr.organization_path })),
		).toEqual([
			fr.organization_chart,
			"Direction générale",
			"Réseau d'agences",
		]);
	});

	it("shows the page's error when the tree can't load, and loads it again", async () => {
		let down = true;
		stubFetch(({ path }) => {
			if (path === "/bff/user") return json(200, signedIn());
			return down
				? problem(404, "http.not_found")
				: json(200, { items: bank, canManageTopLevel: false });
		});
		renderApp("/organization");

		await screen.findByText(fr.page_errorTitle, {}, slow);
		down = false;
		fireEvent.click(screen.getByRole("button", { name: fr.c_retry }));
		await tree();
	});
});

describe("the org chart of a small screen", () => {
	/** The links of the page itself to units, without the shell's. */
	const levelLinks = () =>
		linkNames(screen.getByRole("main")).filter(
			(name) => !petionVille.some(({ title }) => title === name),
		);

	it("goes down one level at a time, and back up by the path", async () => {
		serve();
		renderApp("/organization");
		await unitHeading(fr.organization_chart);
		expect(levelLinks()).toEqual(["Direction généraleVacants : 1\u202f200"]);

		const tap = (name: RegExp) =>
			fireEvent.click(
				within(screen.getByRole("main")).getByRole("link", { name }),
			);
		tap(/^Direction générale/);
		await unitHeading("Direction générale");
		expect(levelLinks()).toEqual([fr.organization_chart, "Réseau d'agences"]);
		screen.getByRole("region", { name: fr.organization_subUnits });

		tap(/^Réseau d'agences/);
		await unitHeading("Réseau d'agences");
		tap(/^Agence de Pétion-Ville/);
		await unitHeading("Agence de Pétion-Ville");
		expect(levelLinks()).toEqual([
			fr.organization_chart,
			"Direction générale",
			"Réseau d'agences",
		]);
		// No sub-units, no section for them.
		expect(
			screen.queryByRole("region", { name: fr.organization_subUnits }),
		).toBeNull();

		tap(/^Direction générale/);
		await unitHeading("Direction générale");
		expect(currentUrl()).toBe("/organization?unit=dg");
	});

	it("moves the focus to the unit that a link opened, since the link is gone", async () => {
		serve();
		renderApp("/organization");
		const chart = await unitHeading(fr.organization_chart);
		// Not on the first page: nothing was lost.
		expect(document.activeElement).not.toBe(chart);

		const link = within(screen.getByRole("main")).getByRole("link");
		act(() => link.focus());
		fireEvent.click(link);

		const heading = await unitHeading("Direction générale");
		await waitFor(() => expect(document.activeElement).toBe(heading));

		const up = screen.getByRole("link", { name: fr.organization_chart });
		act(() => up.focus());
		fireEvent.click(up);
		await waitFor(() =>
			expect(document.activeElement?.textContent).toBe(fr.organization_chart),
		);
		expect(currentUrl()).toBe("/organization");
	});
});

describe("the import", () => {
	const links = () =>
		screen.queryAllByRole("link", { name: fr.organization_import });

	it("is a link next to the chart, for whoever can import", async () => {
		serve({ permissions: [permissions.organizationImport] });
		renderApp("/organization");
		await tree();

		// With the tree, and with the small screen's list of units: the browser shows one of them.
		expect(links()).toHaveLength(2);
		fireEvent.click(links()[0]);

		await waitFor(() => expect(currentUrl()).toBe("/organization/import"));
	});

	it("isn't there for the others", async () => {
		serve({ permissions: [permissions.structureManage] });
		renderApp("/organization");
		await tree();

		expect(links()).toEqual([]);
	});
});

describe("an empty org chart", () => {
	it("leads whoever can import to the import", async () => {
		serve({ units: [], permissions: [permissions.organizationImport] });
		renderApp("/organization");

		await screen.findByText(fr.organization_empty, {}, slow);
		screen.getByText(fr.organization_emptyImport);
		fireEvent.click(screen.getByRole("link", { name: fr.organization_import }));

		await waitFor(() => expect(currentUrl()).toBe("/organization/import"));
		await screen.findByRole(
			"heading",
			{ level: 1, name: fr.organization_import },
			slow,
		);
	});

	it("tells the others who fills it", async () => {
		serve({ units: [] });
		renderApp("/organization");

		await screen.findByText(fr.organization_emptyAsk, {}, slow);
		expect(
			screen.queryByRole("link", { name: fr.organization_import }),
		).toBeNull();
		expect(screen.queryByRole("tree")).toBeNull();
	});
});
