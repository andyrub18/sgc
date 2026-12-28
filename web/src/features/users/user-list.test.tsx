import {
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { currentUrl, renderApp } from "#/test/app";
import {
	json,
	later,
	problem,
	type SentRequest,
	stubFetch,
} from "#/test/fetch";
import { signedIn } from "#/test/org-chart";
import fr from "../../../messages/fr.json";
import type { UserListItem } from "./queries";
import { UserSearch } from "./UserSearch";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const user = (
	displayName: string,
	rest: Partial<UserListItem> = {},
): UserListItem => ({
	id: `u-${displayName}`,
	displayName,
	email: `${displayName.toLowerCase().replace(" ", ".")}@example.org`,
	status: "active",
	invitation: null,
	positions: [],
	...rest,
});

const invitation = (
	state: "sent" | "sending" | "notSent" | "unknown",
): UserListItem["invitation"] => ({
	state,
	requestedAt: state === "unknown" ? null : "2026-12-28T15:00:00Z",
	emailSentAt: state === "sent" ? "2026-12-28T15:00:02Z" : null,
});

const bank = [
	user("Ada Lovelace", { status: "invited", invitation: invitation("sent") }),
	user("Jean Pierre", { status: "invited", invitation: invitation("notSent") }),
	user("Marie Joseph", {
		positions: [
			{
				assignmentId: "a1",
				position: { id: "pv-dir", code: "DIR", title: "Directrice d'agence" },
				unit: { id: "pv", code: "PV", name: "Pétion-Ville" },
				kind: "primary",
			},
			{
				assignmentId: "a2",
				position: { id: "cap-dir", code: "DIC", title: "Directeur" },
				unit: { id: "cap", code: "CAP", name: "Cap-Haïtien" },
				kind: "acting",
			},
		],
	}),
	user("Paul Denis", { status: "invited", invitation: invitation("sending") }),
	user("Rose Michel", { status: "deactivated" }),
	user("Yves Noël", { status: "invited", invitation: invitation("unknown") }),
];

/** The API with these users, `pageSize` at a time. `refuse` answers a request for the list instead, when it returns something. */
function serve(
	users: UserListItem[] = bank,
	{
		pageSize = 50,
		refuse = () => undefined,
	}: {
		pageSize?: number;
		refuse?: (query: URLSearchParams) => Response | undefined;
	} = {},
): SentRequest[] {
	return stubFetch(({ path }) => {
		const url = new URL(path, "http://sgc.test");
		if (url.pathname === "/bff/user") {
			return json(200, signedIn(["identity.users.read"]));
		}
		if (url.pathname === "/api/v1/users") {
			const query = url.searchParams;
			const refusal = refuse(query);
			if (refusal) return later(refusal);
			const found = users.filter(
				({ displayName, status, invitation: pending }) =>
					displayName
						.toLowerCase()
						.includes((query.get("search") ?? "").toLowerCase()) &&
					(!query.has("status") || query.getAll("status").includes(status)) &&
					(!query.has("invitationSent") ||
						(pending !== null && pending.emailSentAt === null)),
			);
			const from = Number(query.get("cursor") ?? 0);
			const to = from + pageSize;
			return later(
				json(200, {
					items: found.slice(from, to),
					nextCursor: to < found.length ? String(to) : null,
				}),
			);
		}
		const id = decodeURIComponent(url.pathname.split("/").at(-1) ?? "");
		const one = users.find((candidate) => candidate.id === id);
		if (one) return json(200, { ...one, lastSignedInAt: null });
		return json(200, { items: [], nextCursor: null });
	});
}

const asked = (sent: SentRequest[]) =>
	sent
		.map(({ path }) => path)
		.filter((path) => /^\/api\/v1\/users(\?|$)/.test(path));

const main = () => within(screen.getByRole("main"));
const names = () =>
	main()
		.getAllByRole("link")
		.map((link) => link.textContent);
const opened = async (name: string) =>
	screen.findByRole("link", { name }, { timeout: 5000 });
const row = (name: string) =>
	screen.getByRole("link", { name }).closest("li") as HTMLElement;
const searchField = () =>
	screen.getByRole("searchbox", { name: fr.users_search }) as HTMLInputElement;
const filterField = () =>
	screen.getByRole("combobox", { name: fr.users_show }) as HTMLSelectElement;
const plain = (text: string) => text.replaceAll("\u00a0", " ");
const status = () => plain(main().getByRole("status").textContent ?? "");
const counted = (count: number) =>
	plain(fr.users_count).replace("{count}", String(count));

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("the users list", () => {
	it("shows each user with their address, their status and their positions", async () => {
		serve();
		renderApp("/users");
		await opened("Marie Joseph");

		expect(names()).toEqual(bank.map(({ displayName }) => displayName));
		expect(status()).toBe(counted(6));
		const marie = within(row("Marie Joseph"));
		marie.getByText("marie.joseph@example.org");
		marie.getByText(fr.users_active);
		marie.getByText("Directrice d'agence");
		marie.getByText("Pétion-Ville");
		expect(marie.getAllByText(fr.organization_acting)).toHaveLength(1);
		expect(marie.getByText("Directeur").textContent).toBe(
			`Directeur${fr.organization_acting}`,
		);
		within(row("Rose Michel")).getByText(fr.organization_deactivated);
		within(row("Rose Michel")).getByText(fr.users_noPosition);
	});

	it("marks the invitations whose email hasn't left, and says nothing of the others", async () => {
		serve();
		renderApp("/users");
		await opened("Jean Pierre");

		const badges = (name: string) =>
			[
				fr.users_active,
				fr.users_invited,
				fr.organization_deactivated,
				fr.users_sending,
				fr.users_notSent,
			].filter((text) => within(row(name)).queryByText(text) !== null);
		expect(badges("Jean Pierre")).toEqual([fr.users_invited, fr.users_notSent]);
		expect(badges("Paul Denis")).toEqual([fr.users_invited, fr.users_sending]);
		expect(badges("Ada Lovelace")).toEqual([fr.users_invited]);
		expect(badges("Yves Noël")).toEqual([fr.users_invited]);
	});

	it("doesn't show the address twice for someone without a name", async () => {
		serve([user("rose@example.org", { email: "rose@example.org" })]);
		renderApp("/users");
		await opened("rose@example.org");

		expect(main().getAllByText("rose@example.org")).toHaveLength(1);
	});

	it.each([
		["active", "status=active", ["Marie Joseph"]],
		[
			"invited",
			"status=invited",
			["Ada Lovelace", "Jean Pierre", "Paul Denis", "Yves Noël"],
		],
		[
			"notSent",
			"invitationSent=false",
			["Jean Pierre", "Paul Denis", "Yves Noël"],
		],
		["deactivated", "status=deactivated", ["Rose Michel"]],
	] as const)("is filtered by the API, and the address keeps it (%s)", async (show, query, expected) => {
		const sent = serve();
		renderApp("/users");
		await opened("Marie Joseph");

		fireEvent.change(filterField(), { target: { value: show } });

		await waitFor(() => expect(names()).toEqual(expected));
		expect(asked(sent).at(-1)).toBe(`/api/v1/users?${query}`);
		expect(currentUrl()).toBe(`/users?show=${show}`);

		fireEvent.change(filterField(), { target: { value: "" } });
		await waitFor(() => expect(names()).toHaveLength(6));
		expect(currentUrl()).toBe("/users");
	});

	it("keeps the users it shows until the next ones are there, and Back's steps as they are", async () => {
		serve();
		renderApp("/users");
		await opened("Marie Joseph");
		const steps = window.history.length;
		const list = row("Marie Joseph").parentElement as HTMLElement;
		expect(list.getAttribute("aria-busy")).toBe("false");

		fireEvent.change(filterField(), { target: { value: "active" } });

		await waitFor(() => expect(list.getAttribute("aria-busy")).toBe("true"));
		expect(names()).toHaveLength(6);
		await waitFor(() => expect(names()).toEqual(["Marie Joseph"]));
		expect(list.getAttribute("aria-busy")).toBe("false");
		expect(window.history.length).toBe(steps);
	});

	it("searches once the user stops typing, along with the filter", async () => {
		const sent = serve();
		renderApp("/users?show=invited");
		await opened("Jean Pierre");

		fireEvent.change(searchField(), { target: { value: "p" } });
		fireEvent.change(searchField(), { target: { value: " pi  " } });

		await waitFor(() => expect(names()).toEqual(["Jean Pierre"]));
		expect(asked(sent)).toEqual([
			"/api/v1/users?status=invited",
			"/api/v1/users?status=invited&search=pi",
		]);
		expect(currentUrl()).toBe("/users?show=invited&search=pi");
		// What the user typed stays as it is.
		expect(searchField().value).toBe(" pi  ");
		expect(status()).toBe(counted(1));
	});

	it("keeps a filter chosen just after typing", async () => {
		serve();
		renderApp("/users");
		await opened("Jean Pierre");

		fireEvent.change(searchField(), { target: { value: "e" } });
		fireEvent.change(filterField(), { target: { value: "deactivated" } });

		await waitFor(() =>
			expect(currentUrl()).toBe("/users?show=deactivated&search=e"),
		);
		await waitFor(() => expect(names()).toEqual(["Rose Michel"]));
		expect(filterField().value).toBe("deactivated");
	});

	it("comes back as it was, from a user's page", async () => {
		const sent = serve();
		renderApp("/users?search=michel&show=deactivated");
		fireEvent.click(await opened("Rose Michel"));
		await screen.findByRole("heading", { level: 2, name: "Rose Michel" });

		window.history.back();

		await waitFor(() => expect(names()).toEqual(["Rose Michel"]));
		expect(searchField().value).toBe("michel");
		expect(filterField().value).toBe("deactivated");
		// The list it had: nothing to wait for.
		expect(asked(sent)).toHaveLength(1);
	});

	it("starts again from the nav, search included", async () => {
		serve();
		renderApp("/users?search=michel");
		await opened("Rose Michel");
		expect(searchField().value).toBe("michel");

		fireEvent.click(screen.getByRole("link", { name: fr.nav_users }));

		await waitFor(() => expect(names()).toHaveLength(6));
		expect(searchField().value).toBe("");
		window.history.back();
		await waitFor(() => expect(searchField().value).toBe("michel"));
	});

	it("doesn't bring back a user who left before their search started", async () => {
		serve();
		renderApp("/users");
		await opened("Marie Joseph");

		fireEvent.change(searchField(), { target: { value: "rose" } });
		fireEvent.click(screen.getByRole("link", { name: "Marie Joseph" }));
		await screen.findByRole("heading", { level: 2, name: "Marie Joseph" });
		await new Promise((resolve) => setTimeout(resolve, 350));

		expect(currentUrl()).toBe("/users/u-Marie%20Joseph");
	});

	it("says that nobody matches", async () => {
		serve();
		renderApp("/users?search=zzz");

		await waitFor(() => expect(status()).toBe(fr.users_none), {
			timeout: 5000,
		});
		expect(main().queryByRole("listitem")).toBeNull();

		// Nor does it say so of the next search before it has answered.
		fireEvent.change(searchField(), { target: { value: "" } });
		await waitFor(() => expect(status()).toBe(""));
		await waitFor(() => expect(names()).toHaveLength(6));
		expect(currentUrl()).toBe("/users");
	});
});

describe("the search field", () => {
	it("waits for a quarter of a second without typing", () => {
		vi.useFakeTimers();
		try {
			const onSearch = vi.fn();
			render(<UserSearch search="" onSearch={onSearch} />);

			fireEvent.change(searchField(), { target: { value: "r" } });
			vi.advanceTimersByTime(249);
			fireEvent.change(searchField(), { target: { value: "ro" } });
			vi.advanceTimersByTime(249);
			expect(onSearch).not.toHaveBeenCalled();
			vi.advanceTimersByTime(1);

			expect(onSearch.mock.calls).toEqual([["ro"]]);
		} finally {
			vi.useRealTimers();
		}
	});
});

describe("a list of several pages", () => {
	const many = Array.from({ length: 7 }, (_, index) => user(`User ${index}`));
	const more = () => screen.queryByRole("button", { name: fr.users_more });

	it("shows the next users after the first ones, and goes on reading there", async () => {
		const sent = serve(many, { pageSize: 3 });
		renderApp("/users");
		await opened("User 2");
		expect(status()).toBe(fr.users_countFirst.replace("{count}", "3"));

		more()?.focus();
		fireEvent.click(more() as HTMLElement);
		// A second press while they load asks for nothing more.
		await waitFor(() =>
			expect(more()?.getAttribute("aria-disabled")).toBe("true"),
		);
		fireEvent.click(more() as HTMLElement);

		await waitFor(() => expect(names()).toHaveLength(6));
		expect(document.activeElement?.textContent).toBe("User 3");
		more()?.focus();
		fireEvent.click(more() as HTMLElement);

		await waitFor(() => expect(names()).toHaveLength(7));
		// The button is gone with the last page.
		expect(more()).toBeNull();
		await waitFor(() =>
			expect(document.activeElement?.textContent).toBe("User 6"),
		);
		expect(status()).toBe(counted(7));
		expect(asked(sent)).toEqual([
			"/api/v1/users",
			"/api/v1/users?cursor=3",
			"/api/v1/users?cursor=6",
		]);
	});

	it("leaves the focus where the user put it meanwhile", async () => {
		serve(many, { pageSize: 3 });
		renderApp("/users");
		await opened("User 2");

		more()?.focus();
		fireEvent.click(more() as HTMLElement);
		searchField().focus();

		await waitFor(() => expect(names()).toHaveLength(6));
		expect(document.activeElement).toBe(searchField());
	});

	it("keeps the users it has when the next ones can't be loaded, and asks for those again", async () => {
		let down = true;
		const sent = serve(many, {
			pageSize: 3,
			refuse: (query) =>
				query.has("cursor") && down
					? problem(403, "http.forbidden")
					: undefined,
		});
		renderApp("/users");
		await opened("User 2");
		fireEvent.click(more() as HTMLElement);

		const retry = await screen.findByRole("button", { name: fr.c_retry });
		expect(names()).toHaveLength(3);
		expect(more()).toBeNull();
		down = false;
		fireEvent.click(retry);

		await waitFor(() => expect(names()).toHaveLength(6));
		expect(asked(sent)).toEqual([
			"/api/v1/users",
			"/api/v1/users?cursor=3",
			"/api/v1/users?cursor=3",
		]);
	});
});

describe("a list that can't be loaded", () => {
	it("says why, and asks for it again", async () => {
		let down = true;
		serve(bank, {
			refuse: () => (down ? problem(400, "http.bad_request") : undefined),
		});
		renderApp("/users");

		const retry = await screen.findByRole(
			"button",
			{ name: fr.c_retry },
			{ timeout: 5000 },
		);
		screen.getByText(fr.err_http_bad_request);
		// It doesn't say that there's nobody.
		expect(status()).toBe("");
		down = false;
		fireEvent.click(retry);

		await opened("Marie Joseph");
	});
});
