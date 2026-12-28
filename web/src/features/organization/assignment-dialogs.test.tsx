import {
	cleanup,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { formatDateTime } from "#/lib/format";
import { renderApp } from "#/test/app";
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
import { json, problem, stubFetch } from "#/test/fetch";
import { signedIn, unit } from "#/test/org-chart";
import fr from "../../../messages/fr.json";
import type { AssignmentFields, OrgPosition, UserAssignment } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

/** The API's clock. The browser's is wrong: nothing on the page may depend on it. */
const now = "2027-01-12T15:00:00.000Z";
const long = "2026-02-02T13:00:00.000Z";
const soon = "2027-03-01T13:00:00.000Z";
const later = "2027-06-30T21:00:00.000Z";
const at = (iso: string) => formatDateTime(iso, "fr", "short");

type Assignment = Pick<
	UserAssignment,
	"id" | "kind" | "startsAt" | "endsAt"
> & { user: string; position: string };

const units: Record<string, string> = {
	dg: "Direction générale",
	pv: "Agence de Pétion-Ville",
	cap: "Agence du Cap-Haïtien",
};
/** Each position's title and unit. */
const positions: Record<string, [title: string, unitId: string]> = {
	director: ["Directrice d'agence", "pv"],
	cashier: ["Caissier", "pv"],
	adviser: ["Conseiller", "cap"],
	old: ["Archiviste", "pv"],
};
const people: Record<string, string> = {
	marie: "Marie Joseph",
	jean: "Jean Pierre",
	paul: "Paul Louis",
	rose: "Rose Désir",
	luc: "Luc Antoine",
};
const assignment = (
	user: string,
	position: string,
	startsAt = long,
	endsAt: string | null = null,
	kind: UserAssignment["kind"] = "primary",
): Assignment => ({
	id: `${user}-${position}`,
	user,
	position,
	kind,
	startsAt,
	endsAt,
});

type Served = {
	assignments?: Assignment[];
	/** The units whose assignments the user manages. */
	managed?: string[];
	/** The roles of the position: the user may read them when they're given. */
	roles?: [name: string, state: UserAssignment["state"]][];
	/** The answer to a change, instead of making it. */
	refuse?: () => Response | undefined;
};

/** The API with the assignments in memory: a change shows in the next answers. */
function serve({
	assignments: initial = [
		assignment("marie", "director"),
		assignment("paul", "director", soon),
		assignment("rose", "director", "2025-01-06T13:00:00.000Z", long),
	],
	managed = ["dg", "pv", "cap"],
	roles,
	refuse = () => undefined,
}: Served = {}) {
	let assignments = initial;
	const changes: [path: string, body: unknown][] = [];
	const state = ({ startsAt, endsAt }: Assignment): UserAssignment["state"] =>
		startsAt > now
			? "future"
			: endsAt !== null && endsAt <= now
				? "past"
				: "current";
	const unitReference = (id: string) => ({
		id,
		code: id.toUpperCase(),
		name: units[id],
	});
	const reference = (id: string) => ({
		id,
		code: id.toUpperCase(),
		title: positions[id][0],
	});
	const details = (id: string): OrgPosition => {
		const holders = (wanted: UserAssignment["state"]) =>
			assignments
				.filter((each) => each.position === id && state(each) === wanted)
				.map(({ id, user, kind, startsAt, endsAt }) => ({
					assignmentId: id,
					user: { id: user, displayName: people[user], isDeactivated: false },
					kind,
					startsAt,
					endsAt,
				}));
		return {
			...reference(id),
			unit: unitReference(positions[id][1]),
			isHead: false,
			reportsTo: null,
			status: id === "old" ? "archived" : "active",
			current: holders("current"),
			future: holders("future"),
			past: holders("past"),
			reports: [],
		};
	};

	const start = (position: string, fields: AssignmentFields) => {
		const startsAt = fields.startsAt ?? now;
		if (fields.replacePrimary) {
			assignments = assignments.map((each) =>
				each.user === fields.userId && state(each) === "current"
					? { ...each, endsAt: startsAt }
					: each,
			);
		}
		assignments = [
			...assignments,
			assignment(
				fields.userId,
				position,
				startsAt,
				fields.endsAt ?? null,
				fields.kind,
			),
		];
	};
	const end = (id: string, endsAt: string | null) => {
		assignments = assignments.flatMap((each) => {
			if (each.id !== id) return [each];
			return state(each) === "future"
				? []
				: [{ ...each, endsAt: endsAt ?? now }];
		});
	};

	const sent = stubFetch(async ({ method, path, request }) => {
		const url = new URL(path, "http://localhost");
		if (method === "POST") {
			const body = await request.json();
			changes.push([url.pathname.replace("/api/v1/organization/", ""), body]);
			const refused = refuse();
			if (refused) return refused;
			const [, kind, id] =
				/(positions|assignments)\/([^/]+)/.exec(url.pathname) ?? [];
			if (kind === "positions") start(id, body);
			else end(id, body.endsAt);
			return json(200, {});
		}
		switch (url.pathname.replace("/api/v1/", "")) {
			case "/bff/user":
				return json(200, signedIn(roles ? ["access.roles.read"] : []));
			case "organization/units":
				return json(200, {
					items: Object.keys(units).map((each) =>
						unit(each, each === "dg" ? null : "dg", units[each], {
							canManageAssignments: managed.includes(each),
						}),
					),
					canManageTopLevel: false,
				});
			case "organization/assignments":
				return json(200, {
					items: assignments
						.filter(({ user }) => user === url.searchParams.get("userId"))
						.map((each) => ({
							id: each.id,
							position: reference(each.position),
							unit: unitReference(positions[each.position][1]),
							kind: each.kind,
							startsAt: each.startsAt,
							endsAt: each.endsAt,
							state: state(each),
						})),
					nextCursor: null,
				});
			case "users/lookup":
				return json(200, {
					items: Object.entries(people)
						.filter(([, name]) =>
							name
								.toLowerCase()
								.includes((url.searchParams.get("q") ?? "").toLowerCase()),
						)
						.map(([id, displayName]) => ({ id, displayName, email: null })),
				});
			case "access/role-assignments":
				return json(200, {
					items: (roles ?? []).map(([name, state], index) => ({
						id: `r${index}`,
						role: { id: name, name },
						state,
					})),
					nextCursor: null,
				});
			default:
				return json(200, details(url.pathname.split("/").at(-1) ?? ""));
		}
	});
	/** The addresses read so far that start with `path`. */
	const reads = (path: string) =>
		sent
			.filter((each) => each.method === "GET" && each.path.startsWith(path))
			.map((each) => each.path);
	return { changes, reads, end };
}

// The first render compiles the route chunks, which can take longer than a query's default second.
const slow = { timeout: 5000 };
const director = "/organization?unit=pv&position=director";
const title = (name = "Directrice d'agence") =>
	screen.findByRole("heading", { level: 2, name }, slow);
/** The texts of a section's items, with those of their buttons. */
const items = (name: string) =>
	[
		...(screen.queryByRole("region", { name })?.querySelector("ul")?.children ??
			[]),
	].map(({ textContent }) => textContent);
const buttons = () =>
	within(screen.getByRole("main"))
		.queryAllByRole("button")
		.map((button) => button.getAttribute("aria-label") ?? button.textContent);

const named = (message: string, name: string) =>
	message.replace(/\{\w+\}/, name);
const endMarie = named(fr.organization_endOf, "Marie Joseph");
const withdrawPaul = named(fr.organization_withdrawOf, "Paul Louis");

/** Opens the position's page, then the dialog of the button `name`. */
async function open(name: string, path = director) {
	renderApp(path);
	await title(path === director ? undefined : "Caissier");
	return openDialog(name);
}
const openAssign = () => open(fr.organization_assign);
/** Looks for `name` in the open dialog, and chooses them. */
async function person(name: string) {
	type(fr.organization_person, name.slice(0, 4));
	await choose(fr.organization_person, name);
}
const kind = (label: string) =>
	fireEvent.click(screen.getByRole("radio", { name: new RegExp(`^${label}`) }));
/** Types the day and the time of an instant in the date field `label`. */
function date(label: string, iso: string) {
	const [day, time] = at(iso).split(/\s+(?:à\s+)?/);
	type(label, day);
	type(named(fr.date_time, label), time);
}

/** What the dialog says about the primary assignment of the person chosen. The picker's own status comes before it. */
const status = () => {
	const all = within(screen.getByRole("dialog")).getAllByRole("status");
	return all[all.length - 1];
};
/** The box to agree to end it. */
const agreement = () => screen.getByRole<HTMLInputElement>("checkbox");
const mayAgree = () => screen.queryByRole("checkbox") !== null;
/** Waits for the notice that the person chosen has a primary assignment. */
const noticeOf = (name: string) =>
	waitFor(() =>
		expect(status().textContent).toContain(
			named(fr.organization_hasPrimary, name),
		),
	);

beforeEach(() => {
	vi.stubEnv("TZ", "America/Port-au-Prince");
});
afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	vi.unstubAllEnvs();
	window.history.replaceState(null, "", "/");
});

describe("the actions on assignments", () => {
	it("show in the units whose assignments the user manages", async () => {
		serve({ managed: ["pv"] });
		renderApp(director);
		await title();

		// Not on those that have ended, and not the position's own: that takes another permission.
		expect(buttons()).toEqual([fr.organization_assign, endMarie, withdrawPaul]);
		// Whoever says a button's text aloud finds it (WCAG 2.2, 2.5.3).
		expect(endMarie.startsWith(fr.organization_end)).toBe(true);
		expect(withdrawPaul.startsWith(fr.organization_withdraw)).toBe(true);
	});

	it("don't show in the others", async () => {
		serve({ managed: ["dg", "cap"] });
		renderApp(director);
		await title();

		expect(items(fr.organization_holders)).toHaveLength(1);
		expect(buttons()).toEqual([]);
	});

	it("don't show for an archived position", async () => {
		serve();
		renderApp("/organization?unit=pv&position=old");
		await title("Archiviste");

		expect(buttons()).toEqual([]);
	});
});

describe("assigning someone", () => {
	itFollowsTheKeyboard(async () => {
		serve();
		// Opened once, its form is there at once the next time.
		const opener = await openAssign();
		submit(fr.c_cancel);
		await dialogClosed();
		return opener;
	});

	it("gives them the position from now on, as their primary one", async () => {
		const { changes, reads } = serve();
		const opener = await openAssign();
		screen.getByRole("dialog", {
			name: named(fr.organization_assignTo, "Directrice d'agence"),
		});
		expect(document.activeElement).toBe(picker(fr.organization_person));
		await person("Jean Pierre");
		expect(status().textContent).toBe("");
		expect(reads("/bff/user")).toHaveLength(1);
		submit(fr.organization_assignSubmit);

		await dialogClosed();
		expect(changes).toEqual([
			[
				"positions/director/assignments",
				{
					userId: "jean",
					kind: "primary",
					startsAt: null,
					endsAt: null,
					replacePrimary: false,
				},
			],
		]);
		expect(items(fr.organization_holders)).toEqual([
			`MJMarie JosephDepuis le ${at(long)}${fr.organization_end}`,
			`JPJean PierreDepuis le ${at(now)}${fr.organization_end}`,
		]);
		expect(document.activeElement).toBe(opener);
		// The position's roles may be those of the user themselves.
		expect(reads("/bff/user")).toHaveLength(2);
	});

	it("makes it an acting one, between two dates", async () => {
		const { changes } = serve();
		await openAssign();
		await person("Jean Pierre");
		kind(fr.organization_acting);
		date(fr.organization_starts, soon);
		date(fr.organization_ends, later);
		submit(fr.organization_assignSubmit);

		await dialogClosed();
		expect(changes[0][1]).toEqual({
			userId: "jean",
			kind: "acting",
			startsAt: soon,
			endsAt: later,
			replacePrimary: false,
		});
		expect(items(fr.organization_upcoming)).toContain(
			`JPJean Pierre${fr.organization_acting}Du ${at(soon)} au ${at(later)}${fr.organization_withdraw}`,
		);
	});

	it("asks for the person, and for whole dates", async () => {
		const { changes } = serve();
		await openAssign();
		type(fr.organization_starts, "12/01");
		type(fr.organization_ends, "31/02/2027");
		submit(fr.organization_assignSubmit);

		await waitFor(() =>
			expect(description(picker(fr.organization_person))).toEqual([
				fr.err_validation_required,
			]),
		);
		expect(description(field(fr.organization_starts))).toEqual([
			fr.organization_startsHint,
			fr.err_validation_format,
		]);
		expect(description(field(fr.organization_ends))).toEqual([
			fr.organization_endsHint,
			fr.err_validation_format,
		]);
		await waitFor(() =>
			expect(document.activeElement).toBe(picker(fr.organization_person)),
		);
		expect(changes).toEqual([]);
	});

	it.each([
		[
			"organization.assignment.user_not_found",
			fr.err_organization_assignment_user_not_found,
			fr.organization_person,
		],
		[
			"organization.assignment.user_deactivated",
			fr.err_organization_assignment_user_deactivated,
			fr.organization_person,
		],
		[
			"organization.assignment.already_holder",
			fr.err_organization_assignment_already_holder,
			fr.organization_person,
		],
		[
			"organization.assignment.end_not_after_start",
			fr.err_organization_assignment_end_not_after_start,
			fr.organization_ends,
		],
	])("says next to its field why it was refused: %s", async (code, message, label) => {
		serve({ refuse: () => problem(409, code) });
		await openAssign();
		await person("Jean Pierre");
		submit(fr.organization_assignSubmit);

		await waitFor(() => expect(description(field(label))).toContain(message));
		await waitFor(() => expect(document.activeElement).toBe(field(label)));
		expect(screen.queryByRole("alert")).toBeNull();
	});

	it.each([
		[
			"organization.assignment.primary_exists",
			fr.err_organization_assignment_primary_exists,
		],
		["organization.position.archived", fr.err_organization_position_archived],
		["organization.position.not_found", fr.err_organization_position_not_found],
		[
			"authorization.permission_missing",
			fr.err_authorization_permission_missing,
		],
	])("shows apart a refusal that is about no field: %s", async (code, message) => {
		serve({ refuse: () => problem(409, code) });
		await openAssign();
		await person("Jean Pierre");
		submit(fr.organization_assignSubmit);

		expect((await screen.findByRole("alert")).textContent).toBe(message);
	});

	it("says that they get the position's roles, and which ones to whoever may read them", async () => {
		const { reads } = serve({
			roles: [
				["Lecteur", "current"],
				["Approbateur", "future"],
				["Éditeur", "current"],
				["Auditeur", "past"],
				["Lecteur", "current"],
			],
		});
		await openAssign();

		screen.getByText(fr.organization_givesRoles);
		await screen.findByText(
			named(fr.organization_rolesGiven, "Approbateur, Éditeur, Lecteur"),
		);
		expect(reads("/api/v1/access")).toEqual([
			"/api/v1/access/role-assignments?principalType=position&principalId=director&pageSize=100",
		]);
	});

	it("says when the position has no role", async () => {
		serve({ roles: [["Auditeur", "past"]] });
		await openAssign();

		await screen.findByText(fr.organization_noRoles);
	});

	it("doesn't ask for the roles that the user may not read", async () => {
		const { reads } = serve();
		await openAssign();
		await person("Jean Pierre");

		screen.getByText(fr.organization_givesRoles);
		expect(reads("/api/v1/access")).toEqual([]);
	});
});

describe("assigning someone who has a primary position", () => {
	const marieAndPaul = [
		assignment("marie", "director"),
		assignment("paul", "adviser", long, later),
	];
	const openCashier = () =>
		open(fr.organization_assign, "/organization?unit=pv&position=cashier");

	it("names it, and ends it when the user agrees", async () => {
		const { changes } = serve();
		await openCashier();
		await person("Marie Joseph");
		await noticeOf("Marie Joseph");
		expect(status().querySelector("li")?.textContent).toBe(
			`Directrice d'agenceAgence de Pétion-VilleDepuis le ${at(long)}`,
		);
		const box = screen.getByRole<HTMLInputElement>("checkbox", {
			name: named(fr.organization_replace, "Directrice d'agence"),
		});
		expect(box.checked).toBe(false);
		fireEvent.click(box);
		submit(fr.organization_assignSubmit);

		await dialogClosed();
		expect(changes[0][1]).toMatchObject({
			userId: "marie",
			replacePrimary: true,
		});
		expect(items(fr.organization_holders)).toHaveLength(1);
	});

	it("doesn't end it without that", async () => {
		const { changes } = serve({
			refuse: () => problem(409, "organization.assignment.primary_exists"),
		});
		await openCashier();
		await person("Marie Joseph");
		await noticeOf("Marie Joseph");
		fireEvent.click(agreement());
		fireEvent.click(agreement());
		submit(fr.organization_assignSubmit);

		expect((await screen.findByRole("alert")).textContent).toBe(
			fr.err_organization_assignment_primary_exists,
		);
		expect(changes[0][1]).toMatchObject({ replacePrimary: false });
	});

	it("says that someone else must end it, where the user may not", async () => {
		serve({ assignments: marieAndPaul, managed: ["pv"] });
		await openCashier();
		await person("Paul Louis");
		await noticeOf("Paul Louis");

		expect(status().textContent).toContain(fr.organization_replaceOther);
		expect(mayAgree()).toBe(false);
	});

	it("says to choose other dates when it starts later", async () => {
		serve();
		await openCashier();
		await person("Paul Louis");
		await noticeOf("Paul Louis");
		expect(status().textContent).toContain(`À partir du ${at(soon)}`);
		expect(status().textContent).toContain(fr.organization_replaceNever);
		expect(mayAgree()).toBe(false);

		// It's over by then.
		date(fr.organization_ends, soon);
		await waitFor(() => expect(status().textContent).toBe(""));
	});

	it("follows the start: from the end of the one they have, nothing is in the way", async () => {
		const { changes } = serve({ assignments: marieAndPaul });
		await openCashier();
		await person("Paul Louis");
		await noticeOf("Paul Louis");
		fireEvent.click(agreement());
		date(fr.organization_starts, later);
		await waitFor(() => expect(status().textContent).toBe(""));
		expect(mayAgree()).toBe(false);
		submit(fr.organization_assignSubmit);

		await dialogClosed();
		expect(changes[0][1]).toMatchObject({
			startsAt: later,
			replacePrimary: false,
		});
	});

	it("doesn't matter for an acting assignment, whatever was agreed before", async () => {
		const { changes } = serve();
		await openCashier();
		await person("Marie Joseph");
		await noticeOf("Marie Joseph");
		fireEvent.click(agreement());
		kind(fr.organization_acting);
		await waitFor(() => expect(status().textContent).toBe(""));
		expect(mayAgree()).toBe(false);
		submit(fr.organization_assignSubmit);

		await dialogClosed();
		expect(changes[0][1]).toMatchObject({
			kind: "acting",
			replacePrimary: false,
		});
	});

	it("asks again for another person", async () => {
		const { changes } = serve({ assignments: marieAndPaul });
		await openCashier();
		await person("Marie Joseph");
		await noticeOf("Marie Joseph");
		fireEvent.click(agreement());
		expect(agreement().checked).toBe(true);
		await person("Paul Louis");
		await noticeOf("Paul Louis");
		expect(agreement().checked).toBe(false);
		submit(fr.organization_assignSubmit);

		await waitFor(() => expect(changes).toHaveLength(1));
		expect(changes[0][1]).toMatchObject({
			userId: "paul",
			replacePrimary: false,
		});
	});
});

describe("ending an assignment", () => {
	it("ends it now", async () => {
		const { changes, reads } = serve();
		await open(endMarie);
		const dialog = screen.getByRole("dialog", { name: endMarie });
		expect(description(dialog)).toEqual([
			named(fr.organization_endText, "Marie Joseph"),
		]);
		expect(description(field(fr.organization_ends))).toEqual([
			fr.organization_endHint,
		]);
		submit(fr.organization_end);

		await dialogClosed();
		expect(changes).toEqual([
			["assignments/marie-director/end", { endsAt: null }],
		]);
		within(
			screen.getByRole("region", { name: fr.organization_holders }),
		).getByText(fr.organization_vacant);
		screen.getByText(named(fr.organization_past, "2"));
		// Its button is gone.
		expect(document.activeElement).toBe(await title());
		expect(reads("/bff/user")).toHaveLength(2);
	});

	it("plans its end, which can then only be moved earlier", async () => {
		const { changes } = serve();
		await open(endMarie);
		date(fr.organization_ends, later);
		submit(fr.organization_end);

		await dialogClosed();
		expect(changes[0][1]).toEqual({ endsAt: later });
		expect(items(fr.organization_holders)).toEqual([
			`MJMarie JosephDu ${at(long)} au ${at(later)}${fr.organization_end}`,
		]);
		expect(document.activeElement).toBe(await title());

		await openDialog(endMarie);
		expect(description(field(fr.organization_ends))).toEqual([
			named(fr.organization_endPlannedHint, at(later)),
		]);
		expect(field(fr.organization_ends).value).toBe("");
	});

	it("asks for a whole date", async () => {
		const { changes } = serve();
		await open(endMarie);
		type(fr.organization_ends, "12/01");
		submit(fr.organization_end);

		await waitFor(() =>
			expect(description(field(fr.organization_ends))).toContain(
				fr.err_validation_format,
			),
		);
		expect(changes).toEqual([]);
	});

	it.each([
		[
			"organization.assignment.end_not_after_start",
			fr.err_organization_assignment_end_not_after_start,
		],
		[
			"organization.assignment.end_after_current",
			fr.err_organization_assignment_end_after_current,
		],
	])("says next to the date why it was refused: %s", async (code, message) => {
		serve({ refuse: () => problem(409, code) });
		await open(endMarie);
		submit(fr.organization_end);

		await waitFor(() =>
			expect(description(field(fr.organization_ends))).toContain(message),
		);
		expect(screen.queryByRole("alert")).toBeNull();
	});

	it.each([
		["organization.assignment.ended", fr.err_organization_assignment_ended],
		[
			"organization.assignment.not_found",
			fr.err_organization_assignment_not_found,
		],
	])("shows apart a refusal about the assignment itself: %s", async (code, message) => {
		serve({ refuse: () => problem(409, code) });
		await open(endMarie);
		submit(fr.organization_end);

		expect((await screen.findByRole("alert")).textContent).toBe(message);
	});
});

describe("an assignment that someone else ends meanwhile", () => {
	it("leaves the focus on the position's title once its dialog closes", async () => {
		const { end } = serve({
			refuse: () => problem(409, "organization.assignment.ended"),
		});
		await open(endMarie);
		end("marie-director", null);
		submit(fr.organization_end);
		await screen.findByRole("alert");
		await waitFor(() => expect(items(fr.organization_holders)).toEqual([]));
		submit(fr.c_cancel);

		await dialogClosed();
		expect(document.activeElement).toBe(await title());
	});
});

describe("withdrawing an assignment that hasn't started", () => {
	it("says that they won't hold the position, then withdraws it", async () => {
		const { changes } = serve();
		await open(withdrawPaul);
		const dialog = screen.getByRole("dialog", { name: withdrawPaul });
		expect(description(dialog)).toEqual([
			named(fr.organization_withdrawText, "Paul Louis"),
		]);
		// Enter alone withdraws nothing.
		expect(document.activeElement?.textContent).toBe(fr.c_cancel);
		submit(fr.organization_withdraw);

		await dialogClosed();
		expect(changes).toEqual([
			["assignments/paul-director/end", { endsAt: null }],
		]);
		expect(
			screen.queryByRole("region", { name: fr.organization_upcoming }),
		).toBeNull();
		expect(document.activeElement).toBe(await title());
	});

	it("leaves the focus on its button when the user cancels", async () => {
		serve();
		const opener = await open(withdrawPaul);
		submit(fr.c_cancel);

		await dialogClosed();
		expect(document.activeElement).toBe(opener);
	});

	it("says why it was refused", async () => {
		serve({
			refuse: () => problem(409, "organization.assignment.ended"),
		});
		await open(withdrawPaul);
		submit(fr.organization_withdraw);

		expect((await screen.findByRole("alert")).textContent).toBe(
			fr.err_organization_assignment_ended,
		);
	});
});
