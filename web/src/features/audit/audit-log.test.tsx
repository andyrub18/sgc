import {
	cleanup,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "#/features/session/queries";
import { formatDateTime, formatNumber } from "#/lib/format";
import { currentUrl, renderApp } from "#/test/app";
import { entry, everyFact } from "#/test/audit-facts";
import { json, problem, type SentRequest, stubFetch } from "#/test/fetch";
import en from "../../../messages/en.json";
import fr from "../../../messages/fr.json";
import ht from "../../../messages/ht.json";
import type { AuditChain, AuditEntryPage } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const admin: CurrentUser = {
	id: "0193b0c4-5f1e-7a00-8000-000000000001",
	displayName: "Marie Joseph",
	email: "marie@example.org",
	locale: null,
	theme: null,
	tourCompleted: true,
	tenant: { displayName: "Unibank", accentColor: "#1d4ed8" },
	permissions: [
		"identity.me.manage",
		"tenancy.branding.read",
		"tenancy.branding.manage",
		"audit.read",
		"audit.verify",
	],
};

const brandingChanged = entry(4, {
	action: "tenancy.branding.changed",
	subjectType: "tenant",
	subjectDisplay: "Unibank SA",
	data: {
		before: { displayName: "Unibank", accentColor: "#1d4ed8" },
		after: { displayName: "Unibank SA", accentColor: "#1d4ed8" },
	},
});
const firstSignIn = entry(3, {
	action: "identity.user.signed_in",
	data: { firstSignIn: true },
	ip: null,
});
const signedOut = entry(2, { actorDisplay: null, subjectDisplay: null });
const bySystem = entry(1, {
	action: "documents.review.reminded",
	actorUserId: null,
	actorDisplay: null,
	data: { days: 3, to: { team: "QA" } },
});

const firstPage: AuditEntryPage = {
	items: [brandingChanged, firstSignIn],
	nextCursor: "after-3",
};
const secondPage: AuditEntryPage = {
	items: [signedOut, bySystem],
	nextCursor: null,
};

/** The BFF, for `user`, and the audit endpoints: `entries` answers the list, `verify` the chain check. */
function serve(
	user: CurrentUser,
	entries: (request: SentRequest) => Response | Promise<Response>,
	verify: () => Response | Promise<Response> = () =>
		problem(404, "http.not_found"),
) {
	return stubFetch((request) => {
		if (request.path === "/bff/user") return json(200, user);
		if (request.path.startsWith("/api/v1/audit/entries")) {
			return entries(request);
		}
		if (request.path === "/api/v1/audit/verify") return verify();
		return problem(404, "http.not_found");
	});
}

/** The two pages above, by cursor. */
const twoPages = ({ path }: SentRequest) =>
	json(
		200,
		new URL(path, "http://sgc.test").searchParams.get("cursor") === "after-3"
			? secondPage
			: firstPage,
	);

const entriesRequests = (sent: SentRequest[]) =>
	sent
		.filter(({ path }) => path.startsWith("/api/v1/audit/entries"))
		.map(({ path }) => path);

/** The table, once the details have loaded too: their code comes after the page's. */
const table = async () => {
	const found = await screen.findByRole("table");
	await waitFor(() => expect(found.querySelector(".animate-pulse")).toBeNull());
	return found;
};

/** The table's rows below its header, as the cells' text. */
function rows(): string[][] {
	return within(screen.getByRole("table"))
		.getAllByRole("row")
		.slice(1)
		.map((row) =>
			within(row)
				.getAllByRole("cell")
				.map((cell) => cell.textContent ?? ""),
		);
}

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("Audit log", () => {
	it("lists the newest entries with what each one says", async () => {
		const sent = serve(admin, twoPages);
		renderApp("/audit");

		await table();
		expect(entriesRequests(sent)).toEqual([
			"/api/v1/audit/entries?pageSize=50",
		]);
		expect(
			within(screen.getByRole("table"))
				.getAllByRole("columnheader")
				.map((header) => header.textContent),
		).toEqual([
			fr.audit_col_when,
			fr.audit_col_action,
			fr.audit_col_actor,
			fr.audit_col_subject,
			fr.audit_col_details,
			fr.audit_col_ip,
		]);
		const [changed, signedIn] = rows();
		expect(changed).toEqual([
			formatDateTime(brandingChanged.occurredAt, "fr"),
			fr.audit_action_tenancy_branding_changed,
			"Marie Joseph",
			"Unibank SA",
			// Only what changed: the name, not the color.
			`${fr.settings_displayName}Unibank → Unibank SA`,
			"192.0.2.10",
		]);
		expect(signedIn.slice(1)).toEqual([
			fr.audit_action_identity_user_signed_in,
			"Marie Joseph",
			"Marie Joseph",
			fr.audit_firstSignIn,
			"—",
		]);
		const time = screen.getAllByRole("table")[0].querySelector("time");
		expect(time?.getAttribute("dateTime")).toBe(brandingChanged.occurredAt);
	});

	it("goes to the next page with its cursor, and back", async () => {
		const sent = serve(admin, twoPages);
		renderApp("/audit");
		await table();
		const previous = screen.getByRole<HTMLButtonElement>("button", {
			name: fr.audit_prev,
		});
		const next = screen.getByRole<HTMLButtonElement>("button", {
			name: fr.audit_next,
		});
		expect(previous.disabled).toBe(true);
		screen.getByText("Page 1");

		fireEvent.click(next);

		await screen.findByText("Page 2");
		await waitFor(() => expect(rows()).toHaveLength(2));
		expect(rows()[0][1]).toBe(fr.audit_action_identity_user_signed_out);
		expect(entriesRequests(sent)).toEqual([
			"/api/v1/audit/entries?pageSize=50",
			"/api/v1/audit/entries?pageSize=50&cursor=after-3",
		]);
		// The last page: no next cursor.
		expect(next.disabled).toBe(true);
		expect(previous.disabled).toBe(false);

		fireEvent.click(previous);

		await screen.findByText("Page 1");
		expect(rows()[0][1]).toBe(fr.audit_action_tenancy_branding_changed);
	});

	it("goes as deep as the log goes, and back a page at a time", async () => {
		const page = (seq: number, nextCursor: string | null) =>
			json(200, {
				items: [entry(seq, { subjectDisplay: `Page ${seq}` })],
				nextCursor,
			});
		const sent = serve(admin, ({ path }) => {
			const cursor = new URL(path, "http://sgc.test").searchParams.get(
				"cursor",
			);
			if (cursor === "c1") return page(2, "c2");
			if (cursor === "c2") return page(3, null);
			return page(1, "c1");
		});
		renderApp("/audit");
		await table();
		const subject = () => rows()[0][3];
		const click = (name: string) =>
			fireEvent.click(screen.getByRole("button", { name }));

		click(fr.audit_next);
		await waitFor(() => expect(subject()).toBe("Page 2"));
		click(fr.audit_next);
		await waitFor(() => expect(subject()).toBe("Page 3"));
		screen.getByText("Page 3", { selector: "span" });
		expect(entriesRequests(sent).at(-1)).toBe(
			"/api/v1/audit/entries?pageSize=50&cursor=c2",
		);

		click(fr.audit_prev);
		await waitFor(() => expect(subject()).toBe("Page 2"));
		screen.getByText("Page 2", { selector: "span" });
		click(fr.audit_prev);
		await waitFor(() => expect(subject()).toBe("Page 1"));
	});

	it("shows a changed color with its swatch, and nothing more for a sign-in that isn't the first", async () => {
		const colorChanged = entry(6, {
			action: "tenancy.branding.changed",
			data: {
				before: { displayName: "Unibank", accentColor: "#1d4ed8" },
				after: { displayName: "Unibank", accentColor: "#0f766e" },
			},
		});
		const signedInAgain = entry(5, {
			action: "identity.user.signed_in",
			data: { firstSignIn: false },
		});
		serve(admin, () =>
			json(200, { items: [colorChanged, signedInAgain], nextCursor: null }),
		);
		renderApp("/audit");
		await table();

		const [changed, signedIn] = rows();
		expect(changed[4]).toBe(`${fr.settings_accentColor}#1d4ed8 → #0f766e`);
		const swatches = [
			...screen
				.getAllByRole("row")[1]
				.querySelectorAll<HTMLElement>("[aria-hidden='true'][style]"),
		].map((swatch) => swatch.style.backgroundColor);
		expect(swatches).toEqual(["rgb(29, 78, 216)", "rgb(15, 118, 110)"]);
		expect(signedIn[1]).toBe(fr.audit_action_identity_user_signed_in);
		// Empty, and not only without text: a narrow screen would show the column's title alone.
		const cells = within(screen.getAllByRole("row")[2]).getAllByRole("cell");
		expect(cells.map((cell) => cell.matches(":empty"))).toEqual([
			false,
			false,
			false,
			false,
			true,
			false,
		]);
	});

	it("keeps the page on screen, without Next, while the next one loads", async () => {
		let answer: (response: Response) => void = () => {};
		serve(admin, (request) =>
			request.path.includes("cursor=")
				? new Promise<Response>((resolve) => (answer = resolve))
				: twoPages(request),
		);
		renderApp("/audit");
		await table();
		const next = screen.getByRole<HTMLButtonElement>("button", {
			name: fr.audit_next,
		});

		fireEvent.click(next);

		await screen.findByText("Page 2");
		expect(screen.getByRole("table").getAttribute("aria-busy")).toBe("true");
		expect(rows()[0][1]).toBe(fr.audit_action_tenancy_branding_changed);
		expect(next.disabled).toBe(true);

		answer(json(200, secondPage));
		await waitFor(() =>
			expect(screen.getByRole("table").getAttribute("aria-busy")).toBe("false"),
		);
		expect(rows()[0][1]).toBe(fr.audit_action_identity_user_signed_out);
	});

	it("shows an action it doesn't know by its code and data, and the system as the actor", async () => {
		serve(admin, () => json(200, secondPage));
		renderApp("/audit");
		await table();

		const [unnamed, system] = rows();
		// No name: the actor's id, and no subject.
		expect(unnamed.slice(1, 4)).toEqual([
			fr.audit_action_identity_user_signed_out,
			admin.id,
			"—",
		]);
		expect(unnamed[4]).toBe("");
		expect(system.slice(1, 5)).toEqual([
			"documents.review.reminded",
			fr.audit_system,
			"Marie Joseph",
			'days 3to {"team":"QA"}',
		]);
	});

	it("names every action, in each language, and never shows its code", async () => {
		const files: Record<string, Record<string, string>> = { fr, ht, en };
		for (const locale of ["fr", "ht", "en"]) {
			serve(admin, () => json(200, { items: everyFact, nextCursor: null }));
			renderApp(locale === "fr" ? "/audit" : `/${locale}/audit`);

			const text = (await table()).textContent ?? "";
			expect(rows().map((cells) => cells[1])).toEqual(
				everyFact.map(
					({ action }) =>
						files[locale][`audit_action_${action.replaceAll(".", "_")}`],
				),
			);
			// No code of an action or a permission, no id, and no data shown as it is.
			expect(text).not.toMatch(/[a-z]\.[a-z_]+\.[a-z]|019b1c2e/);
			expect(
				screen.getByRole("table").querySelector("dl.font-mono"),
			).toBeNull();
			cleanup();
		}
	});

	it("gives each value its column's title, for the screens without room for the columns", async () => {
		serve(admin, twoPages);
		renderApp("/audit");

		const [, row] = within(await table()).getAllByRole("row");
		expect(
			within(row)
				.getAllByRole("cell")
				.map((cell) => cell.dataset.label),
		).toEqual([
			fr.audit_col_when,
			fr.audit_col_action,
			fr.audit_col_actor,
			fr.audit_col_subject,
			fr.audit_col_details,
			fr.audit_col_ip,
		]);
	});

	it("says when the log is empty", async () => {
		serve(admin, () => json(200, { items: [], nextCursor: null }));
		renderApp("/audit");

		await screen.findByText(fr.audit_empty);
		expect(screen.queryByRole("table")).toBeNull();
		expect(screen.queryByRole("button", { name: fr.audit_next })).toBeNull();
	});

	it("says why the log couldn't be read, and reads it again", async () => {
		let fail = true;
		const sent = serve(admin, (request) =>
			fail ? problem(409, "audit.entries.unreadable") : twoPages(request),
		);
		renderApp("/audit");

		const alert = await screen.findByRole("alert");
		expect(alert.textContent).toContain(fr.err_audit_entries_unreadable);
		const tries = entriesRequests(sent).length;
		fail = false;
		fireEvent.click(within(alert).getByRole("button", { name: fr.c_retry }));

		await table();
		expect(screen.queryByRole("alert")).toBeNull();
		expect(entriesRequests(sent)).toHaveLength(tries + 1);
	});

	it("is in the page's language, with one h1, the TopBar's", async () => {
		serve(admin, twoPages);
		renderApp("/en/audit");

		await table();
		expect(rows()[0].slice(0, 2)).toEqual([
			formatDateTime(brandingChanged.occurredAt, "en"),
			en.audit_action_tenancy_branding_changed,
		]);
		screen.getByRole("button", { name: en.audit_verify });
		expect(
			screen.getAllByRole("heading", { level: 1 }).map((h) => h.textContent),
		).toEqual([en.nav_audit]);
	});
});

describe("Audit log's filter", () => {
	const actionField = () =>
		screen.getByRole<HTMLSelectElement>("combobox", {
			name: fr.audit_col_action,
		});
	const fromField = () =>
		screen.getByLabelText<HTMLInputElement>(fr.audit_from);
	const toField = () => screen.getByLabelText<HTMLInputElement>(fr.audit_to);
	const clear = () => screen.queryByRole("button", { name: fr.audit_clear });
	const change = (field: HTMLElement, value: string) =>
		fireEvent.change(field, { target: { value } });
	/** The query of the last request, without the page's size. */
	const asked = (sent: SentRequest[]) => {
		const { searchParams } = new URL(
			entriesRequests(sent).at(-1) ?? "",
			"http://sgc.test",
		);
		searchParams.delete("pageSize");
		return [...searchParams];
	};

	/** The server's own filter, on the entries of the two pages. */
	const filtered = ({ path }: SentRequest) => {
		const query = new URL(path, "http://sgc.test").searchParams;
		const actions = query.getAll("action");
		return json(200, {
			items: [...firstPage.items, ...secondPage.items].filter(
				({ action }) => actions.length === 0 || actions.includes(action),
			),
			nextCursor: null,
		});
	};

	beforeEach(() => {
		vi.stubEnv("TZ", "America/Port-au-Prince");
	});
	afterEach(() => {
		vi.unstubAllEnvs();
	});

	it("keeps one action, which the address keeps, and shows every entry again", async () => {
		const sent = serve(admin, filtered);
		renderApp("/audit");
		await table();
		expect(rows()).toHaveLength(4);
		expect(clear()).toBeNull();

		change(actionField(), "identity.user.signed_in");

		await waitFor(() => expect(rows()).toHaveLength(1));
		expect(asked(sent)).toEqual([["action", "identity.user.signed_in"]]);
		expect(currentUrl()).toBe("/audit?action=identity.user.signed_in");
		expect(actionField().value).toBe("identity.user.signed_in");

		change(actionField(), "");

		await waitFor(() => expect(rows()).toHaveLength(4));
		expect(currentUrl()).toBe("/audit");
	});

	it("keeps a whole area's actions", async () => {
		const sent = serve(admin, filtered);
		renderApp("/audit");
		await table();

		fireEvent.change(actionField(), { target: { value: "access" } });

		await screen.findByText(fr.audit_none);
		expect(asked(sent)).toEqual(
			[
				"access.role.created",
				"access.role.changed",
				"access.role.deleted",
				"access.role_assignment.granted",
				"access.role_assignment.changed",
				"access.role_assignment.revoked",
			].map((action) => ["action", action]),
		);
	});

	it("offers each action once, by area, and no whole area for a single action", async () => {
		serve(admin, twoPages);
		renderApp("/audit");
		await table();

		const groups = [...actionField().querySelectorAll("optgroup")];
		expect(groups.map(({ label }) => label)).toEqual([
			fr.nav_organization,
			fr.nav_users,
			fr.nav_roles,
			fr.nav_settings,
		]);
		expect(groups.map((group) => group.children[0].textContent)).toEqual([
			...[fr.nav_organization, fr.nav_users, fr.nav_roles].map((area) =>
				fr.audit_allOf.replace("{area}", area),
			),
			fr.audit_action_tenancy_branding_changed,
		]);
		// The names as the log writes them, never a code.
		expect(
			[...actionField().options].filter(({ text }) =>
				/[a-z]\.[a-z]/.test(text),
			),
		).toEqual([]);
	});

	it("keeps the entries from the start of the first day to the end of the last one, in the user's time zone", async () => {
		const sent = serve(admin, filtered);
		renderApp("/audit");
		await table();

		change(fromField(), "01/12/2026");
		await waitFor(() =>
			expect(asked(sent)).toEqual([["from", "2026-12-01T05:00:00.000Z"]]),
		);
		change(toField(), "10/12/2026");

		await waitFor(() =>
			expect(asked(sent)).toEqual([
				["from", "2026-12-01T05:00:00.000Z"],
				["to", "2026-12-11T05:00:00.000Z"],
			]),
		);
		expect(currentUrl()).toBe("/audit?from=2026-12-01&to=2026-12-10");
	});

	it("asks for nothing while a date is half typed, nor for a period that ends before it starts", async () => {
		const sent = serve(admin, filtered);
		renderApp("/audit?from=2026-12-10");
		await table();
		const requests = entriesRequests(sent).length;

		change(toField(), "09/12");
		expect(currentUrl()).toBe("/audit?from=2026-12-10");

		change(toField(), "09/12/2026");

		await waitFor(() =>
			expect(toField().getAttribute("aria-invalid")).toBe("true"),
		);
		screen.getByText(fr.err_period_reversed);
		expect(entriesRequests(sent)).toHaveLength(requests);
		expect(asked(sent)).toEqual([["from", "2026-12-10T05:00:00.000Z"]]);
	});

	it("starts from the address, which a colleague may have sent", async () => {
		const sent = serve(admin, filtered);
		renderApp("/audit?action=identity&from=2026-12-01&to=2026-12-31");
		await table();

		// One request: the page shows what its loader asked for.
		expect(entriesRequests(sent)).toHaveLength(1);
		expect(actionField().value).toBe("identity");
		expect([fromField().value, toField().value]).toEqual([
			"01/12/2026",
			"31/12/2026",
		]);
		expect(rows()).toHaveLength(2);
	});

	it("shows every entry, and no filter, for an address that asks for what it doesn't know", async () => {
		const sent = serve(admin, filtered);
		renderApp(
			"/audit?action=documents.review.reminded&from=2026-02-30&to=demain",
		);
		await table();

		expect(asked(sent)).toEqual([]);
		expect(actionField().value).toBe("");
		expect([fromField().value, toField().value]).toEqual(["", ""]);
		expect(clear()).toBeNull();
	});

	it("starts again at the first page with another filter, and keeps it from page to page", async () => {
		const sent = serve(admin, twoPages);
		renderApp("/audit");
		await table();
		fireEvent.click(screen.getByRole("button", { name: fr.audit_next }));
		await screen.findByText("Page 2");

		change(actionField(), "identity.user.signed_in");

		await screen.findByText("Page 1");
		await waitFor(() =>
			expect(asked(sent)).toEqual([["action", "identity.user.signed_in"]]),
		);
		const next = screen.getByRole<HTMLButtonElement>("button", {
			name: fr.audit_next,
		});
		await waitFor(() => expect(next.disabled).toBe(false));
		fireEvent.click(next);
		await waitFor(() =>
			expect(asked(sent)).toEqual([
				["action", "identity.user.signed_in"],
				["cursor", "after-3"],
			]),
		);
	});

	it("keeps the entries it shows until the next ones are there", async () => {
		let answer: (response: Response) => void = () => {};
		serve(admin, (request) =>
			request.path.includes("action=")
				? new Promise<Response>((resolve) => (answer = resolve))
				: twoPages(request),
		);
		renderApp("/audit");
		await table();

		change(actionField(), "identity.user.signed_out");

		await waitFor(() =>
			expect(screen.getByRole("table").getAttribute("aria-busy")).toBe("true"),
		);
		expect(rows()).toHaveLength(2);
		answer(json(200, { items: [signedOut], nextCursor: null }));
		await waitFor(() => expect(rows()).toHaveLength(1));
	});

	it("says that no entry matches, to a screen reader too, and clears the whole filter", async () => {
		serve(admin, (request) =>
			/action=|from=/.test(request.path)
				? json(200, { items: [], nextCursor: null })
				: twoPages(request),
		);
		renderApp("/audit?action=organization&from=2026-12-01&to=2026-12-31");

		const none = await screen.findByText(fr.audit_none);
		expect(none.closest("[role='status']")).not.toBeNull();
		expect(screen.queryByText(fr.audit_empty)).toBeNull();
		expect(screen.queryByRole("button", { name: fr.audit_next })).toBeNull();

		fireEvent.click(screen.getByRole("button", { name: fr.audit_clear }));

		// The button is gone with the filter, and had the focus.
		expect(document.activeElement).toBe(actionField());
		await table();
		expect(currentUrl()).toBe("/audit");
		expect([actionField().value, fromField().value, toField().value]).toEqual([
			"",
			"",
			"",
		]);
		expect(clear()).toBeNull();
	});

	it("clears half a date too, which the address doesn't have", async () => {
		serve(admin, twoPages);
		renderApp("/audit?action=identity");
		await table();
		change(toField(), "31/12");

		fireEvent.click(screen.getByRole("button", { name: fr.audit_clear }));

		await waitFor(() => expect(currentUrl()).toBe("/audit"));
		expect(toField().value).toBe("");
	});
});

describe("Verify chain", () => {
	/** What the check says, next to its button. */
	const chainStatus = () => {
		const button = screen.getByRole("button", {
			name: new RegExp(`${fr.audit_verify}|${fr.audit_verifying}`),
		});
		return within(button.parentElement as HTMLElement).getByRole("status");
	};
	const intact: AuditChain = {
		intact: true,
		verifiedEntries: 1234,
		head: { seq: 1234, hash: "9f86d081884c7d65" },
		brokenLink: null,
	};

	it("checks the chain only when asked, and says it is intact", async () => {
		const sent = serve(admin, twoPages, () => json(200, intact));
		renderApp("/audit");
		await table();
		expect(sent.some(({ path }) => path === "/api/v1/audit/verify")).toBe(
			false,
		);

		fireEvent.click(screen.getByRole("button", { name: fr.audit_verify }));

		const status = chainStatus();
		await waitFor(() =>
			expect(status.textContent).toContain(
				fr.audit_intact.replace("{count}", formatNumber(1234, "fr")),
			),
		);
		expect(status.textContent).toContain(
			fr.audit_head.replace("{seq}", formatNumber(1234, "fr")),
		);
		expect(within(status).getByText("9f86d081884c7d65").tagName).toBe("CODE");
	});

	it("says where the chain is broken and why", async () => {
		serve(admin, twoPages, () =>
			json(200, {
				intact: false,
				verifiedEntries: 41,
				head: null,
				brokenLink: { seq: 42, problem: "prev_hash_mismatch" },
			} satisfies AuditChain),
		);
		renderApp("/audit");
		await table();

		fireEvent.click(screen.getByRole("button", { name: fr.audit_verify }));

		const status = chainStatus();
		await waitFor(() =>
			expect(status.textContent).toContain(
				fr.audit_broken.replace("{seq}", "42"),
			),
		);
		expect(status.textContent).toContain(fr.audit_problem_prev_hash_mismatch);
		expect(status.textContent).not.toContain(
			fr.audit_intact.replace("{count}", "41"),
		);
	});

	it("shows Verifying while it runs, and can't be started twice", async () => {
		let answer: (response: Response) => void = () => {};
		const sent = serve(
			admin,
			twoPages,
			() => new Promise<Response>((resolve) => (answer = resolve)),
		);
		renderApp("/audit");
		await table();

		fireEvent.click(screen.getByRole("button", { name: fr.audit_verify }));
		const verifying = await screen.findByRole<HTMLButtonElement>("button", {
			name: fr.audit_verifying,
		});
		expect(verifying.disabled).toBe(true);
		fireEvent.click(verifying);
		expect(
			sent.filter(({ path }) => path === "/api/v1/audit/verify"),
		).toHaveLength(1);

		answer(json(200, intact));
		await screen.findByRole("button", { name: fr.audit_verify });
	});

	it("says why it couldn't check the chain", async () => {
		serve(admin, twoPages, () =>
			problem(403, "authorization.permission_missing"),
		);
		renderApp("/audit");
		await table();

		fireEvent.click(screen.getByRole("button", { name: fr.audit_verify }));

		const status = chainStatus();
		await waitFor(() =>
			expect(status.textContent).toContain(
				fr.err_authorization_permission_missing,
			),
		);
	});
});

describe("Audit page permissions", () => {
	it("hides Verify chain from a user who may read but not verify", async () => {
		serve(
			{
				...admin,
				permissions: admin.permissions.filter((p) => p !== "audit.verify"),
			},
			twoPages,
		);
		renderApp("/audit");

		await table();
		expect(screen.queryByRole("button", { name: fr.audit_verify })).toBeNull();
	});

	it("tells a user who can't read the log, and doesn't ask for it", async () => {
		const sent = serve(
			{
				...admin,
				permissions: ["identity.me.manage", "tenancy.branding.read"],
			},
			twoPages,
		);
		renderApp("/audit");

		await screen.findByText(fr.forbidden_title);
		expect(screen.queryByRole("table")).toBeNull();
		expect(screen.queryByRole("button", { name: fr.audit_verify })).toBeNull();
		expect(entriesRequests(sent)).toEqual([]);
	});
});
