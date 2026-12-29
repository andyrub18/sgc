import {
	act,
	cleanup,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { formatDateTime } from "#/lib/format";
import { currentUrl, renderApp } from "#/test/app";
import {
	choose,
	description,
	dialogClosed,
	field,
	itFollowsTheKeyboard,
	openDialog,
	picker,
	submit,
	type,
} from "#/test/dialog";
import { json, problem, type SentRequest, stubFetch } from "#/test/fetch";
import { signedIn, unit } from "#/test/org-chart";
import { roleAssignment } from "#/test/roles";
import fr from "../../../messages/fr.json";
import type { OrgPosition, OrgUnit, PositionHolder } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

/** A position as the fake API keeps it. */
type Stored = {
	id: string;
	code: string;
	title: string;
	unitId: string;
	reportsToId: string | null;
	status: "active" | "archived";
} & Pick<OrgPosition, "current" | "future" | "past">;

const position = (
	id: string,
	unitId: string,
	title: string,
	rest: Partial<Stored> = {},
): Stored => ({
	id,
	code: id.toUpperCase(),
	title,
	unitId,
	reportsToId: null,
	status: "active",
	current: [],
	future: [],
	past: [],
	...rest,
});

const holder = (
	displayName: string,
	startsAt: string,
	endsAt: string | null = null,
	kind: PositionHolder["kind"] = "primary",
	isDeactivated = false,
): PositionHolder => ({
	assignmentId: `a-${displayName}`,
	user: { id: `u-${displayName}`, displayName, isDeactivated },
	kind,
	startsAt,
	endsAt,
});

const start = "2026-12-01T13:00:00Z";
const end = "2027-01-31T22:00:00Z";
const at = (iso: string) => formatDateTime(iso, "fr", "short");

const positions = [
	position("dg-dir", "dg", "Directeur général"),
	position("cap-dir", "cap", "Directeur d'agence", { reportsToId: "dg-dir" }),
	position("pv-dir", "pv", "Directrice d'agence", {
		reportsToId: "dg-dir",
		current: [
			holder("Marie Joseph", start),
			holder("Jean Pierre", start, end, "acting", true),
		],
		future: [holder("Paul Louis", end)],
		past: [holder("Rose Désir", "2025-01-06T13:00:00Z", start)],
	}),
	position("pv-cai", "pv", "Caissier", { reportsToId: "pv-dir" }),
	position("pv-old", "pv", "Archiviste", {
		status: "archived",
		reportsToId: "pv-dir",
		past: [holder("Rose Désir", "2025-01-06T13:00:00Z", start)],
	}),
];

type Served = {
	/** The units where the user may change the structure: all of them by default. */
	managed?: string[];
	/** Each unit's head. */
	heads?: Record<string, string>;
	/** The answer to a change, instead of making it. */
	refuse?: () => Response | undefined;
	/** The answer to a position's details, instead of them. */
	details?: () => Response | undefined | Promise<Response | undefined>;
	/** The answer to a position's roles, which the user may then read. */
	roles?: () => Response;
};

/** The API with the org chart in memory: a change shows in the next answers. */
function serve({
	managed = ["dg", "pv", "cap"],
	heads: initialHeads = { pv: "pv-dir" },
	refuse = () => undefined,
	details = () => undefined,
	roles,
}: Served = {}) {
	let stored = positions;
	const heads: Record<string, string | null> = { ...initialHeads };
	const names: Record<string, [parentId: string | null, name: string]> = {
		dg: [null, "Direction générale"],
		cap: ["dg", "Agence du Cap-Haïtien"],
		pv: ["dg", "Agence de Pétion-Ville"],
	};
	const find = (id: string | null) => stored.find((each) => each.id === id);
	const active = (unitId: string) =>
		stored.filter((each) => each.unitId === unitId && each.status === "active");
	const reference = (id: string | null) => {
		const found = find(id);
		return found
			? { id: found.id, code: found.code, title: found.title }
			: null;
	};
	const unitItem = (id: string): OrgUnit =>
		unit(id, names[id][0], names[id][1], {
			head: reference(heads[id] ?? null),
			positionCount: active(id).length,
			vacantPositionCount: active(id).filter(
				({ current }) => current.length === 0,
			).length,
			canManageStructure: managed.includes(id),
		});
	const inUnit = ({ id, code, title, unitId }: Stored) => ({
		id,
		code,
		title,
		unit: { id: unitId, code: unitId.toUpperCase(), name: names[unitId][1] },
	});

	const bodies: unknown[] = [];
	async function change({ method, path, request }: SentRequest) {
		const text = await request.text();
		const body = text === "" ? undefined : JSON.parse(text);
		bodies.push(body);
		const refused = refuse();
		if (refused) return refused;

		const [, kind, id = "new", action] =
			/(units|positions)(?:\/([^/]+)(?:\/(\w+))?)?$/.exec(path) ?? [];
		if (kind === "units") {
			heads[id] = body.positionId;
			return json(200, {});
		}
		if (method === "POST" && action === undefined) {
			stored = [...stored, position(id, body.unitId, body.title, body)];
		} else {
			stored = stored.map((each) =>
				each.id === id
					? { ...each, ...(action ? { status: "archived" } : body) }
					: each,
			);
			// A head that moves or is archived leaves its unit without one.
			for (const [unitId, head] of Object.entries(heads)) {
				if (!active(unitId).some((each) => each.id === head)) {
					heads[unitId] = null;
				}
			}
		}
		return json(200, find(id));
	}
	const sent = stubFetch(async (request) => {
		const { method, path } = request;
		if (path === "/bff/user") {
			return json(200, signedIn(roles && ["access.roles.read"]));
		}
		if (path.startsWith("/api/v1/access/role-assignments") && roles) {
			return roles();
		}
		if (method !== "GET") return change(request);
		const [, kind, id] =
			/organization\/(units|positions)(?:\/([^/?]+))?/.exec(path) ?? [];
		if (kind === "units" && !id) {
			return json(200, {
				items: Object.keys(names).map(unitItem),
				canManageTopLevel: false,
			});
		}
		if (kind === "units") {
			return json(200, {
				...unitItem(id),
				positions: active(id).map((each) => ({
					...reference(each.id),
					reportsTo: reference(each.reportsToId),
					status: each.status,
					holders: each.current,
				})),
			});
		}
		if (!id) {
			return json(200, {
				items: stored
					.filter(({ status }) => status === "active")
					.map((each) => ({ ...inUnit(each), isHead: false, holders: [] })),
				nextCursor: null,
			});
		}
		const found = find(id);
		if (!found) return problem(404, "organization.position.not_found");
		const above = find(found.reportsToId);
		return (
			(await details()) ??
			json(200, {
				...inUnit(found),
				isHead: heads[found.unitId] === id,
				reportsTo: above ? inUnit(above) : null,
				status: found.status,
				current: found.current,
				future: found.future,
				past: found.past,
				reports: stored
					.filter((each) => each.reportsToId === id && each.status === "active")
					.map(inUnit),
			} satisfies OrgPosition)
		);
	});
	const short = (path: string) => path.replace("/api/v1/organization", "");
	/** The changes sent, each with its body. */
	const changes = () =>
		sent
			.filter(({ method }) => method !== "GET")
			.map(({ method, path }, index) => [
				`${method} ${short(path)}`,
				bodies[index],
			]);
	const reads = () =>
		sent
			.filter(({ method }) => method === "GET")
			.map(({ path }) => short(path));
	return { changes, reads };
}

// The first render compiles the route chunks, which can take longer than a query's default second.
const slow = { timeout: 5000 };
const title = (name: string) =>
	screen.findByRole("heading", { level: 2, name }, slow);
const main = () => within(screen.getByRole("main"));
const link = (name: string | RegExp) => main().getByRole("link", { name });
const hasButton = (name: string) =>
	main().queryByRole("button", { name }) !== null;
const treeItem = (name: string) =>
	screen.getByRole("treeitem", { name: new RegExp(`^${name}`) });
/** The texts of a section's items. */
const items = (name: string) =>
	[
		...(screen.getByRole("region", { name }).querySelector("ul")?.children ??
			[]),
	].map(({ textContent }) => textContent);
/** What a line of the position's summary says, such as "Unité". */
const summary = (name: string) =>
	screen.getByText(name, { selector: "dt" }).nextElementSibling?.textContent;

const petionVille = "/organization?unit=pv";
const director = `${petionVille}&position=pv-dir`;
const cashier = `${petionVille}&position=pv-cai`;

/** Opens Pétion-Ville, and gives the link to its position `name`. */
async function linkInUnit(name: string) {
	renderApp(petionVille);
	await title("Agence de Pétion-Ville");
	return main().findByRole("link", { name });
}
/** Opens the page, then the dialog of the button `name`. */
async function open(path: string, heading: string, name: string) {
	renderApp(path);
	await title(heading);
	await main().findByRole("button", { name });
	return openDialog(name);
}

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("a position", () => {
	it("opens from its unit, in the unit's place, and Back goes back to the unit", async () => {
		serve();
		const inList = await linkInUnit("Directrice d'agence");
		act(() => inList.focus());
		fireEvent.click(inList);

		const heading = await title("Directrice d'agence");
		expect(currentUrl()).toBe(director);
		expect(
			treeItem("Agence de Pétion-Ville").getAttribute("aria-selected"),
		).toBe("true");
		// The link is gone, with the list.
		await waitFor(() => expect(document.activeElement).toBe(heading));

		act(() => window.history.back());
		const unitHeading = await title("Agence de Pétion-Ville");
		expect(currentUrl()).toBe(petionVille);
		await waitFor(() => expect(document.activeElement).toBe(unitHeading));
	});

	it.each([
		["loads", undefined],
		["doesn't load", problem(404, "organization.position.not_found")],
	])("gives the focus to its title once there's one, when it %s", async (_, refused) => {
		let answer = () => {};
		const answered = new Promise<Response | undefined>((resolve) => {
			answer = () => resolve(refused?.clone());
		});
		serve({ details: () => answered });
		const inList = await linkInUnit("Caissier");
		act(() => inList.focus());
		fireEvent.click(inList);
		await waitFor(() => expect(currentUrl()).toBe(cashier));
		await waitFor(() => expect(document.activeElement).toBe(document.body));
		answer();

		if (refused === undefined) {
			const heading = await title("Caissier");
			await waitFor(() => expect(document.activeElement).toBe(heading));
			return;
		}
		await screen.findByText(fr.err_organization_position_not_found);
		act(() => window.history.back());
		const unitHeading = await title("Agence de Pétion-Ville");
		await waitFor(() => expect(document.activeElement).toBe(unitHeading));
	});

	it("shows its unit, its code, and that it's the head", async () => {
		const { reads } = serve();
		renderApp(director);
		const heading = await title("Directrice d'agence");

		screen.getByText("PV-DIR");
		expect(summary(fr.organization_unit)).toBe("Agence de Pétion-Ville");
		main().getByText(fr.organization_head);
		// The page doesn't ask for the unit, which doesn't show.
		expect(reads()).toEqual(["/bff/user", "/positions/pv-dir", "/units"]);
		// Nothing was lost on the first page.
		expect(document.activeElement).not.toBe(heading);
	});

	it("shows who holds it, will hold it and held it, with the dates", async () => {
		serve();
		renderApp(director);
		await title("Directrice d'agence");

		expect(items(fr.organization_holders)).toEqual([
			`MJMarie JosephDepuis le ${at(start)}`,
			`JPJean Pierre${fr.organization_acting}${fr.organization_deactivated}Du ${at(start)} au ${at(end)}`,
		]);
		expect(items(fr.organization_upcoming)).toEqual([
			`PLPaul LouisÀ partir du ${at(end)}`,
		]);
		const past = screen.getByText(fr.organization_past.replace("{count}", "1"));
		// They only show when the user asks.
		expect(past.closest("details")?.open).toBe(false);
		expect(past.closest("details")?.textContent).toContain(
			`Rose DésirDu ${at("2025-01-06T13:00:00Z")} au ${at(start)}`,
		);
	});

	it("says that nobody holds it, and shows no empty section", async () => {
		serve();
		renderApp(cashier);
		await title("Caissier");

		within(
			screen.getByRole("region", { name: fr.organization_holders }),
		).getByText(fr.organization_vacant);
		expect(main().queryByText(fr.organization_head)).toBeNull();
		for (const name of [fr.organization_upcoming, fr.organization_reports]) {
			expect(screen.queryByRole("region", { name })).toBeNull();
		}
		expect(screen.getByRole("main").querySelector("details")).toBeNull();
	});

	it("leads to the position it reports to, and to those that report to it, in any unit", async () => {
		serve();
		renderApp(director);
		await title("Directrice d'agence");
		expect(summary(fr.organization_reportsTo)).toBe(
			"Directeur généralDirection générale",
		);
		// Not the archived one.
		expect(items(fr.organization_reports)).toEqual([
			"CaissierAgence de Pétion-Ville",
		]);
		expect(link("Directeur général").getAttribute("href")).toBe(
			"/organization?unit=dg&position=dg-dir",
		);

		fireEvent.click(link("Directeur général"));
		await title("Directeur général");
		expect(currentUrl()).toBe("/organization?unit=dg&position=dg-dir");
		expect(summary(fr.organization_reportsTo)).toBe(fr.organization_none);
		expect(items(fr.organization_reports)).toEqual([
			"Directeur d'agenceAgence du Cap-Haïtien",
			"Directrice d'agenceAgence de Pétion-Ville",
		]);

		const report = link(/^Directeur d'agence/);
		act(() => report.focus());
		fireEvent.click(report);
		const heading = await title("Directeur d'agence");
		expect(currentUrl()).toBe("/organization?unit=cap&position=cap-dir");
		await waitFor(() => expect(document.activeElement).toBe(heading));
	});

	it("gives the focus to the title of a position seen before, which shows at once", async () => {
		serve();
		renderApp(cashier);
		await title("Caissier");
		const goUp = async () => {
			act(() => link("Directrice d'agence").focus());
			fireEvent.click(link("Directrice d'agence"));
			const heading = await title("Directrice d'agence");
			await waitFor(() => expect(document.activeElement).toBe(heading));
		};
		await goUp();
		act(() => window.history.back());
		await title("Caissier");

		// Its page has a link at the same place, to another position.
		await goUp();
	});

	it("leads back to its unit: by its name, by the tree, and by the path of a small screen", async () => {
		serve();
		renderApp(cashier);
		await title("Caissier");
		const path = within(
			screen.getByRole("navigation", { name: fr.organization_path }),
		);
		expect(
			path.getAllByRole("link").map(({ textContent }) => textContent),
		).toEqual([
			fr.organization_chart,
			"Direction générale",
			"Agence de Pétion-Ville",
		]);
		const [, inSummary] = main().getAllByRole("link", {
			name: "Agence de Pétion-Ville",
		});
		fireEvent.click(inSummary);
		await title("Agence de Pétion-Ville");
		expect(currentUrl()).toBe(petionVille);

		fireEvent.click(await main().findByRole("link", { name: "Caissier" }));
		await title("Caissier");
		fireEvent.click(treeItem("Agence de Pétion-Ville"));
		await title("Agence de Pétion-Ville");
		expect(currentUrl()).toBe(petionVille);
	});

	it.each([
		["names no unit", "/organization?position=pv-cai"],
		["names the unit it left", "/organization?unit=cap&position=pv-cai"],
	])("shows in its unit when the link %s", async (_, address) => {
		serve();
		renderApp(address);
		await title("Caissier");

		await waitFor(() => expect(currentUrl()).toBe(cashier));
		await waitFor(() =>
			expect(
				treeItem("Agence de Pétion-Ville").getAttribute("aria-selected"),
			).toBe("true"),
		);
		// It's still the first page: the focus stays where the browser puts it.
		expect(document.activeElement).toBe(document.body);
	});

	it("shows an archived one, which nobody can change or hold", async () => {
		serve();
		renderApp(`${petionVille}&position=pv-old`);
		await title("Archiviste");

		screen.getByText(fr.organization_positionArchived);
		expect(
			screen.queryByRole("region", { name: fr.organization_holders }),
		).toBeNull();
		screen.getByText(fr.organization_past.replace("{count}", "1"));
		expect(hasButton(fr.c_edit)).toBe(false);
		expect(hasButton(fr.c_archive)).toBe(false);
	});

	it("says why it doesn't show, next to the tree, and loads it again", async () => {
		let refused = true;
		serve({
			details: () => (refused ? problem(403, "http.forbidden") : undefined),
		});
		renderApp(cashier);

		const alert = await screen.findByRole("alert", {}, slow);
		treeItem("Agence de Pétion-Ville");
		refused = false;
		fireEvent.click(within(alert).getByRole("button", { name: fr.c_retry }));

		await title("Caissier");
		expect(screen.queryByRole("alert")).toBeNull();
	});
});

describe("a position's roles", () => {
	const branch = { id: "pv", code: "PV", name: "Agence de Pétion-Ville" };
	const principal = { type: "position", id: "pv-dir" } as const;
	const given = [
		roleAssignment("Lecteur", { principal, state: "future", validFrom: end }),
		roleAssignment("Responsable d'agence", {
			principal,
			unit: branch,
			includeSubUnits: true,
			ineffectivePermissions: ["identity.users.read"],
		}),
		roleAssignment("Auditeur", { principal, state: "past", validTo: end }),
	];
	const list = (items: unknown[]) => json(200, { items, nextCursor: null });
	const section = async () =>
		within(await screen.findByRole("region", { name: fr.nav_roles }));

	it("show with where each counts, what it doesn't give there and its dates", async () => {
		const { reads } = serve({ roles: () => list(given) });
		renderApp(director);
		await title("Directrice d'agence");
		const roles = await section();
		const noEffect = fr.roles_noEffect.replace(
			"{permissions}",
			fr.permission_identity_users_read,
		);
		await roles.findByText(noEffect);

		expect(items(fr.nav_roles)).toEqual([
			`Responsable d'agence${branch.name} et ses sous-unités${noEffect}Depuis le ${at(start)}`,
			`Lecteur${fr.organization_upcoming}${fr.roles_everywhere}À partir du ${at(end)}`,
		]);
		expect(link("Lecteur").getAttribute("href")).toBe("/roles/lecteur");
		const past = roles.getByText("Auditeur").closest("details");
		expect(past?.open).toBe(false);
		expect(past?.querySelector("summary")?.textContent).toBe(
			fr.users_pastRoles.replace("{count}", "1"),
		);
		expect(reads().filter((path) => path.startsWith("/api/v1/access"))).toEqual(
			[
				"/api/v1/access/role-assignments?principalType=position&principalId=pv-dir&pageSize=100",
			],
		);
	});

	it("say when there's none", async () => {
		serve({ roles: () => list([]) });
		renderApp(cashier);
		await title("Caissier");

		(await section()).getByText(fr.organization_noRoles);
	});

	it("say why they're missing, and are asked for again", async () => {
		let down = true;
		serve({
			roles: () => (down ? problem(400, "http.bad_request") : list(given)),
		});
		renderApp(director);
		await title("Directrice d'agence");
		const roles = await section();
		await roles.findByText(fr.err_http_bad_request);
		expect(roles.queryByText(fr.organization_noRoles)).toBeNull();

		down = false;
		fireEvent.click(roles.getByRole("button", { name: fr.c_retry }));
		await roles.findByText("Lecteur");
	});

	it("aren't asked for, nor shown, without the permission", async () => {
		const { reads } = serve();
		renderApp(director);
		await title("Directrice d'agence");

		expect(screen.queryByRole("region", { name: fr.nav_roles })).toBeNull();
		expect(reads().filter((path) => path.startsWith("/api/v1/access"))).toEqual(
			[],
		);
	});

	it("don't show for an archived position, which gives them to nobody", async () => {
		serve({ roles: () => list(given) });
		renderApp(`${petionVille}&position=pv-old`);
		await title("Archiviste");

		expect(screen.queryByRole("region", { name: fr.nav_roles })).toBeNull();
	});
});

describe("the actions on positions", () => {
	it("show in the units that the user manages", async () => {
		serve({ managed: ["pv"] });
		const inList = await linkInUnit("Caissier");
		expect(hasButton(fr.organization_addPosition)).toBe(true);
		expect(hasButton(fr.organization_chooseHead)).toBe(true);

		fireEvent.click(inList);
		await title("Caissier");
		expect(hasButton(fr.c_edit)).toBe(true);
		expect(hasButton(fr.c_archive)).toBe(true);
	});

	it("don't show in the others", async () => {
		serve({ managed: ["cap"] });
		const inList = await linkInUnit("Caissier");
		expect(hasButton(fr.organization_addPosition)).toBe(false);
		expect(hasButton(fr.organization_chooseHead)).toBe(false);

		fireEvent.click(inList);
		await title("Caissier");
		expect(hasButton(fr.c_edit)).toBe(false);
		expect(hasButton(fr.c_archive)).toBe(false);
	});
});

describe("adding a position", () => {
	function fill(code = " PV-GUI ") {
		type(fr.organization_positionTitle, "Guichetier");
		type(fr.organization_code, code);
	}
	const openIt = () =>
		open(petionVille, "Agence de Pétion-Ville", fr.organization_addPosition);

	it("adds it to the unit that shows, then shows it", async () => {
		const { changes } = serve();
		await openIt();
		screen.getByRole("dialog", {
			name: fr.organization_addPositionTo.replace(
				"{unit}",
				"Agence de Pétion-Ville",
			),
		});
		expect(document.activeElement).toBe(field(fr.organization_positionTitle));
		// It goes in this unit: no other to choose.
		expect(
			screen.queryByRole("combobox", { name: fr.organization_unit }),
		).toBeNull();
		fill();
		await choose(fr.organization_reportsTo, "Directrice d'agence");
		submit(fr.c_add);

		const heading = await title("Guichetier");
		await dialogClosed();
		expect(changes()).toEqual([
			[
				"POST /positions",
				{
					title: "Guichetier",
					code: "PV-GUI",
					unitId: "pv",
					reportsToId: "pv-dir",
				},
			],
		]);
		expect(currentUrl()).toBe(`${petionVille}&position=new`);
		await waitFor(() => expect(document.activeElement).toBe(heading));
		// The chart counts it.
		expect(treeItem("Agence de Pétion-Ville").textContent).toContain(
			fr.organization_vacantCount.replace("{count}", "2"),
		);
	});

	it("takes one that reports to none", async () => {
		const { changes } = serve();
		await openIt();
		fill();
		submit(fr.c_add);

		await title("Guichetier");
		expect(changes()[0][1]).toMatchObject({ reportsToId: null });
	});

	it("says what's wrong with each field, and goes to the first one", async () => {
		const { changes } = serve();
		await openIt();
		submit(fr.c_add);

		await waitFor(() =>
			expect(description(field(fr.organization_positionTitle))).toEqual([
				fr.err_validation_required,
			]),
		);
		expect(description(field(fr.organization_code))).toEqual([
			fr.organization_positionCodeHint,
			fr.err_validation_required,
		]);
		await waitFor(() =>
			expect(document.activeElement).toBe(field(fr.organization_positionTitle)),
		);
		expect(changes()).toEqual([]);
	});

	it.each([
		[
			"organization.position.code_taken",
			fr.err_organization_position_code_taken,
			fr.organization_code,
		],
		[
			"organization.position.reports_to_not_found",
			fr.err_organization_position_reports_to_not_found,
			fr.organization_reportsTo,
		],
		[
			"organization.position.reports_to_archived",
			fr.err_organization_position_reports_to_archived,
			fr.organization_reportsTo,
		],
	])("says next to its field why it was refused: %s", async (code, message, label) => {
		serve({ refuse: () => problem(409, code) });
		await openIt();
		fill();
		submit(fr.c_add);

		await waitFor(() => expect(description(field(label))).toContain(message));
		await waitFor(() => expect(document.activeElement).toBe(field(label)));
		expect(screen.queryByRole("alert")).toBeNull();
	});

	it.each([
		[
			"organization.position.unit_archived",
			fr.err_organization_position_unit_archived,
		],
		["organization.unit.not_found", fr.err_organization_unit_not_found],
	])("shows a refusal about the unit apart, as no field is about it: %s", async (code, message) => {
		serve({ refuse: () => problem(409, code) });
		await openIt();
		fill();
		submit(fr.c_add);

		expect((await screen.findByRole("alert")).textContent).toBe(message);
	});
});

describe("editing a position", () => {
	it("changes its title, code and reporting line", async () => {
		const { changes } = serve();
		const opener = await open(cashier, "Caissier", fr.c_edit);
		screen.getByRole("dialog", {
			name: fr.organization_editTitle.replace("{name}", "Caissier"),
		});
		expect(
			[
				fr.organization_positionTitle,
				fr.organization_code,
				fr.organization_unit,
				fr.organization_reportsTo,
			].map((label) => field(label).value),
		).toEqual([
			"Caissier",
			"PV-CAI",
			"Agence de Pétion-Ville",
			"Directrice d'agence",
		]);
		expect(description(picker(fr.organization_unit))).toEqual([
			fr.organization_positionUnitHint,
		]);

		type(fr.organization_positionTitle, "Caissier principal");
		type(fr.organization_reportsTo, "");
		submit(fr.c_save);

		await title("Caissier principal");
		await dialogClosed();
		expect(changes()).toEqual([
			[
				"PUT /positions/pv-cai",
				{
					title: "Caissier principal",
					code: "PV-CAI",
					unitId: "pv",
					reportsToId: null,
				},
			],
		]);
		expect(summary(fr.organization_reportsTo)).toBe(fr.organization_none);
		expect(currentUrl()).toBe(cashier);
		expect(document.activeElement).toBe(opener);
	});

	it("moves it to another unit that the user manages, and follows it there", async () => {
		const { changes } = serve({ managed: ["pv", "cap"] });
		fireEvent.click(await linkInUnit("Directrice d'agence"));
		await title("Directrice d'agence");
		const opener = await openDialog(fr.c_edit);
		expect(description(picker(fr.organization_unit))).toEqual([
			fr.organization_positionHeadHint,
		]);
		fireEvent.click(picker(fr.organization_unit));
		await waitFor(() =>
			expect(
				screen
					.getAllByRole("option")
					.map(({ firstChild }) => firstChild?.textContent),
			).toEqual(["Agence du Cap-Haïtien", "Agence de Pétion-Ville"]),
		);
		await choose(fr.organization_unit, "Agence du Cap-Haïtien");
		submit(fr.c_save);

		await dialogClosed();
		expect(changes()[0][1]).toMatchObject({ unitId: "cap" });
		await waitFor(() =>
			expect(currentUrl()).toBe("/organization?unit=cap&position=pv-dir"),
		);
		expect(summary(fr.organization_unit)).toBe("Agence du Cap-Haïtien");
		expect(
			treeItem("Agence du Cap-Haïtien").getAttribute("aria-selected"),
		).toBe("true");
		expect(main().queryByText(fr.organization_head)).toBeNull();
		expect(document.activeElement).toBe(opener);

		// The address before the move isn't one more step back.
		act(() => window.history.back());
		await title("Agence de Pétion-Ville");
		screen.getByText(fr.organization_none);
	});

	it("asks for a unit, with the other fields in error", async () => {
		const { changes } = serve();
		await open(cashier, "Caissier", fr.c_edit);
		type(fr.organization_positionTitle, " ");
		type(fr.organization_unit, "");
		expect(description(picker(fr.organization_unit))).toEqual([
			fr.organization_positionUnitHint,
		]);
		submit(fr.c_save);

		await waitFor(() =>
			expect(description(picker(fr.organization_unit))).toEqual([
				fr.organization_positionUnitHint,
				fr.err_validation_required,
			]),
		);
		expect(description(field(fr.organization_positionTitle))).toEqual([
			fr.err_validation_required,
		]);
		expect(changes()).toEqual([]);

		await choose(fr.organization_unit, "Agence du Cap-Haïtien");
		expect(description(picker(fr.organization_unit))).toEqual([
			fr.organization_positionUnitHint,
		]);
	});

	it.each([
		[
			"organization.position.reporting_cycle",
			fr.err_organization_position_reporting_cycle,
			fr.organization_reportsTo,
		],
		[
			"organization.position.unit_archived",
			fr.err_organization_position_unit_archived,
			fr.organization_unit,
		],
		[
			"organization.unit.not_found",
			fr.err_organization_unit_not_found,
			fr.organization_unit,
		],
	])("says next to its field why it was refused: %s", async (code, message, label) => {
		serve({ refuse: () => problem(409, code) });
		await open(cashier, "Caissier", fr.c_edit);
		submit(fr.c_save);

		await waitFor(() => expect(description(picker(label))).toContain(message));
		expect(screen.queryByRole("alert")).toBeNull();
	});

	it("shows a refusal about the position itself apart", async () => {
		serve({ refuse: () => problem(409, "organization.position.archived") });
		await open(cashier, "Caissier", fr.c_edit);
		submit(fr.c_save);

		expect((await screen.findByRole("alert")).textContent).toBe(
			fr.err_organization_position_archived,
		);
	});
});

describe("archiving a position", () => {
	it("says that it's final, then archives it and shows its unit", async () => {
		const { changes } = serve();
		await open(cashier, "Caissier", fr.c_archive);
		const dialog = screen.getByRole("dialog", {
			name: fr.organization_archiveTitle.replace("{name}", "Caissier"),
		});
		expect(description(dialog)).toEqual([fr.organization_positionArchiveFinal]);
		// Enter alone doesn't archive.
		expect(document.activeElement?.textContent).toBe(fr.c_cancel);
		submit(fr.c_archive);

		const heading = await title("Agence de Pétion-Ville");
		await dialogClosed();
		expect(changes()).toEqual([["POST /positions/pv-cai/archive", undefined]]);
		expect(currentUrl()).toBe(petionVille);
		await waitFor(() =>
			expect(items(fr.organization_positions)).toHaveLength(1),
		);
		await waitFor(() => expect(document.activeElement).toBe(heading));
	});

	it.each([
		[
			"organization.position.has_reports",
			fr.err_organization_position_has_reports,
		],
		[
			"organization.position.has_holders",
			fr.err_organization_position_has_holders,
		],
	])("says what to do first: %s", async (code, message) => {
		serve({ refuse: () => problem(409, code) });
		await open(director, "Directrice d'agence", fr.c_archive);
		submit(fr.c_archive);

		expect((await screen.findByRole("alert")).textContent).toBe(message);
		expect(currentUrl()).toBe(director);
	});
});

describe("choosing the head of a unit", () => {
	const openIt = () =>
		open(petionVille, "Agence de Pétion-Ville", fr.organization_chooseHead);
	const option = (name: string | RegExp) =>
		screen.getByRole<HTMLInputElement>("radio", { name });

	itFollowsTheKeyboard(async () => {
		serve();
		// Opened once, its form is there at once the next time.
		const opener = await openIt();
		submit(fr.c_cancel);
		await dialogClosed();
		return opener;
	});

	it("starts from the head it has, among the unit's positions", async () => {
		serve();
		await openIt();
		const dialog = within(
			screen.getByRole("dialog", {
				name: fr.organization_headOf.replace(
					"{unit}",
					"Agence de Pétion-Ville",
				),
			}),
		);
		const group = within(
			dialog.getByRole("group", { name: fr.organization_headPosition }),
		);

		expect(
			group
				.getAllByRole<HTMLInputElement>("radio")
				.map(({ labels, checked }) => [labels?.[0].textContent, checked]),
		).toEqual([
			["Directrice d'agencePV-DIR", true],
			["CaissierPV-CAI", false],
			[fr.organization_none, false],
		]);
		expect(document.activeElement).toBe(option(/^Directrice d'agence/));
	});

	it("chooses another", async () => {
		const { changes } = serve();
		const opener = await openIt();
		fireEvent.click(option(/^Caissier/));
		submit(fr.c_save);

		await dialogClosed();
		expect(changes()).toEqual([
			["PUT /units/pv/head", { positionId: "pv-cai" }],
		]);
		expect(summary(fr.organization_head)).toBe("Caissier");
		expect(items(fr.organization_positions)).toEqual([
			expect.not.stringContaining(fr.organization_head),
			expect.stringContaining(fr.organization_head),
		]);
		expect(document.activeElement).toBe(opener);
	});

	it("leaves the unit without one", async () => {
		const { changes } = serve();
		await openIt();
		fireEvent.click(option(fr.organization_none));
		submit(fr.c_save);

		await dialogClosed();
		expect(changes()).toEqual([["PUT /units/pv/head", { positionId: null }]]);
		expect(summary(fr.organization_head)).toBe(fr.organization_none);
	});

	it("starts from none when the unit has no head", async () => {
		serve({ heads: {} });
		await openIt();

		expect(option(fr.organization_none).checked).toBe(true);
		expect(document.activeElement).toBe(option(fr.organization_none));
	});

	it.each([
		[
			"organization.unit.head_outside_unit",
			fr.err_organization_unit_head_outside_unit,
		],
		["organization.position.archived", fr.err_organization_position_archived],
		["organization.unit.archived", fr.err_organization_unit_archived],
	])("says why it was refused: %s", async (code, message) => {
		serve({ refuse: () => problem(409, code) });
		await openIt();
		fireEvent.click(option(/^Caissier/));
		submit(fr.c_save);

		expect((await screen.findByRole("alert")).textContent).toBe(message);
		expect(option(/^Caissier/).checked).toBe(true);
	});
});
