import {
	act,
	cleanup,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { Permission } from "#/features/session/permissions";
import { formatDateTime } from "#/lib/format";
import { renderApp } from "#/test/app";
import { json, problem, stubFetch } from "#/test/fetch";
import { signedIn } from "#/test/org-chart";
import { catalog, role, roleAssignment } from "#/test/roles";
import fr from "../../../messages/fr.json";
import type { RoleAssignment } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const auditor = role("Auditeur", ["audit.read"]);
const pv = { id: "pv", code: "PV", name: "Agence de Pétion-Ville" };
const at = (iso: string) => formatDateTime(iso, "fr", "short");
const start = "2026-12-01T13:00:00Z";
const later = "2027-01-31T22:00:00Z";

const given = (rest: Parameters<typeof roleAssignment>[1]) =>
	roleAssignment("Auditeur", rest);
const marie = given({});
const director = {
	type: "position",
	id: "pv-dir",
	name: "Directrice d'agence",
	code: "DIR-PV",
	unit: pv,
} as const;

type Answer = () => Response | Promise<Response>;
const list = (items: RoleAssignment[], nextCursor: string | null = null) =>
	json(200, { items, nextCursor });

/** The API with the role "Auditeur". `answers` has its assignments, by what the page asks: whether they have ended, and the cursor. */
function serve(
	answers: Record<string, Answer>,
	permissions: Permission[] = ["access.roles.read", "identity.users.read"],
) {
	const asked: string[] = [];
	stubFetch(({ path }) => {
		const { pathname, searchParams } = new URL(path, "http://sgc.test");
		switch (pathname) {
			case "/bff/user":
				return json(200, signedIn(permissions));
			case "/api/v1/access/permissions":
				return json(200, { items: catalog });
			case "/api/v1/access/role-assignments": {
				expect(searchParams.get("roleId")).toBe("auditeur");
				const cursor = searchParams.get("cursor");
				const ended = searchParams.get("ended") === "true" ? "ended" : "open";
				const page = cursor === null ? ended : `${ended} ${cursor}`;
				asked.push(page);
				return answers[page]?.() ?? list([]);
			}
			default:
				return json(200, auditor);
		}
	});
	return asked;
}

const open = async () => {
	renderApp("/roles/auditeur");
	const section = await screen.findByRole("region", {
		name: fr.roles_holders,
	});
	await waitFor(() =>
		expect(section.querySelector("li, p, [role=alert]")).not.toBeNull(),
	);
	return section;
};
/** Each row's texts, in order. */
const rows = (list: Element) =>
	[...list.querySelectorAll("li")].map((row) =>
		[...row.querySelectorAll("a, span, p")]
			.filter(
				(text) =>
					text.children.length === 0 && text.closest("[aria-hidden]") === null,
			)
			.map(({ textContent }) => textContent),
	);
const link = (name: string) => screen.getByRole("link", { name });
const more = () => screen.getByRole("button", { name: fr.c_more });

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("who has a role", () => {
	it("is a list of people and positions, each with where the role counts and its dates", async () => {
		serve({
			open: () =>
				list([
					given({
						principal: { id: "paul", name: "Paul Louis" },
						validFrom: later,
						state: "future",
					}),
					given({
						principal: director,
						unit: pv,
						includeSubUnits: true,
						validTo: later,
					}),
					marie,
				]),
		});
		const section = await open();

		expect(rows(section)).toEqual([
			[
				"Paul Louis",
				fr.organization_upcoming,
				fr.roles_everywhere,
				fr.organization_from.replace("{start}", at(later)),
			],
			[
				"Directrice d'agence",
				fr.roles_position
					.replace("{code}", "DIR-PV")
					.replace("{unit}", pv.name),
				fr.roles_inUnitAndBelow.replace("{unit}", pv.name),
				fr.organization_period
					.replace("{start}", at(start))
					.replace("{end}", at(later)),
			],
			[
				"Marie Joseph",
				fr.roles_everywhere,
				fr.organization_since.replace("{start}", at(start)),
			],
		]);
		// The role is the position's, whoever holds it: its page in the org chart says who.
		expect(section.textContent).toContain(fr.roles_holdersNote);
		expect(link("Directrice d'agence").getAttribute("href")).toBe(
			"/organization?unit=pv&position=pv-dir",
		);
		expect(link("Marie Joseph").getAttribute("href")).toBe("/users/marie");
		expect(screen.queryByText(fr.roles_pastHolders)).toBeNull();
	});

	it("says when nobody has it, and nothing of positions while none does", async () => {
		serve({});
		const section = await open();
		within(section).getByText(fr.roles_noHolder);
		cleanup();

		serve({ open: () => list([marie]) });
		const withMarie = await open();
		await within(withMarie).findByText("Marie Joseph");
		expect(withMarie.textContent).not.toContain(fr.roles_holdersNote);
		expect(withMarie.textContent).not.toContain(fr.roles_noHolder);
	});

	it("names the permissions that give nothing on a unit", async () => {
		serve({
			open: () =>
				list([
					given({
						unit: pv,
						ineffectivePermissions: ["audit.read", "identity.users.read"],
					}),
				]),
		});
		const section = await open();

		// In the order of the role's own list, not the API's.
		await within(section).findByText(
			fr.roles_noEffect.replace(
				"{permissions}",
				`${fr.permission_identity_users_read}, ${fr.permission_audit_read}`,
			),
		);
	});

	it("says who is deactivated and which position is archived", async () => {
		serve({
			open: () =>
				list([
					given({ principal: { isInactive: true } }),
					given({ principal: { ...director, isInactive: true } }),
				]),
		});
		const section = await open();

		expect(rows(section).map(([name, mark]) => [name, mark])).toEqual([
			["Marie Joseph", fr.organization_deactivated],
			["Directrice d'agence", fr.organization_positionArchived],
		]);
	});

	it("shows those that ended on demand", async () => {
		serve({
			open: () => list([marie]),
			ended: () =>
				list([
					given({
						principal: { id: "rose", name: "Rose Désir" },
						validTo: later,
						state: "past",
					}),
				]),
		});
		const section = await open();

		const summary = await within(section).findByText(fr.roles_pastHolders);
		const past = summary.closest("details") as HTMLDetailsElement;
		expect(past.open).toBe(false);
		expect(rows(past).map(([name]) => name)).toEqual(["Rose Désir"]);
	});
});

describe("a role that many have", () => {
	const paul = given({ principal: { id: "paul", name: "Paul Louis" } });
	const jean = given({ principal: { id: "jean", name: "Jean Pierre" } });

	it.each<[string, Permission[], (name: string) => HTMLElement]>([
		["", ["access.roles.read", "identity.users.read"], link],
		[
			", on its row where the user may not open the person's page",
			["access.roles.read"],
			(name) => screen.getByText(name).closest("li") as HTMLElement,
		],
	])("shows them a page at a time, and the reading goes on at the first new one%s", async (_, permissions, target) => {
		const asked = serve(
			{
				open: () => list([marie], "2"),
				"open 2": () => list([paul, jean]),
			},
			permissions,
		);
		const section = await open();
		await within(section).findByText("Marie Joseph");
		expect(screen.queryByRole("link", { name: "Marie Joseph" }) !== null).toBe(
			permissions.includes("identity.users.read"),
		);
		act(() => more().focus());
		fireEvent.click(more());

		await within(section).findByText("Jean Pierre");
		expect(rows(section).map(([name]) => name)).toEqual([
			"Marie Joseph",
			"Paul Louis",
			"Jean Pierre",
		]);
		await waitFor(() =>
			expect(document.activeElement).toBe(target("Paul Louis")),
		);
		expect(screen.queryByRole("button", { name: fr.c_more })).toBeNull();
		expect(asked.filter((page) => page.startsWith("open"))).toEqual([
			"open",
			"open 2",
		]);
	});

	it("pages those that ended on their own", async () => {
		serve({
			ended: () => list([paul], "2"),
			"ended 2": () => list([jean]),
		});
		const section = await open();
		await within(section).findByText(fr.roles_pastHolders);
		fireEvent.click(more());

		await within(section).findByText("Jean Pierre");
		within(section).getByText(fr.roles_noHolder);
	});

	it("keeps the ones it has when the next page doesn't come, and asks for that page again", async () => {
		const answers = [
			() => problem(403, "authorization.permission_missing"),
			() => list([paul]),
		];
		serve({
			open: () => list([marie], "2"),
			"open 2": () => (answers.shift() as Answer)(),
		});
		const section = await open();
		await within(section).findByText("Marie Joseph");
		fireEvent.click(more());

		await within(section).findByRole("alert");
		within(section).getByText("Marie Joseph");
		fireEvent.click(within(section).getByRole("button", { name: fr.c_retry }));
		await within(section).findByText("Paul Louis");
		expect(screen.queryByRole("alert")).toBeNull();
	});
});

describe("when who has the role can't be loaded", () => {
	const refused = () => problem(403, "authorization.permission_missing");

	it("says why once, and doesn't say that nobody has it", async () => {
		const answers: Record<string, Answer> = { open: refused, ended: refused };
		serve(answers);
		const section = await open();

		await within(section).findByRole("alert");
		expect(within(section).getAllByRole("alert")).toHaveLength(1);
		expect(section.textContent).not.toContain(fr.roles_noHolder);

		answers.open = () => list([marie]);
		fireEvent.click(within(section).getByRole("button", { name: fr.c_retry }));
		await within(section).findByText("Marie Joseph");
		// The others are still missing.
		expect(within(section).getAllByRole("alert")).toHaveLength(1);
	});

	it("says why the past ones are missing", async () => {
		const answers: Record<string, Answer> = {
			open: () => list([marie]),
			ended: refused,
		};
		serve(answers);
		const section = await open();

		await within(section).findByRole("alert");
		within(section).getByText("Marie Joseph");
		answers.ended = () => list([]);
		fireEvent.click(within(section).getByRole("button", { name: fr.c_retry }));
		await waitFor(() => expect(screen.queryByRole("alert")).toBeNull());
	});
});
