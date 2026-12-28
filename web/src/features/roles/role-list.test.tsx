import {
	cleanup,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { currentUrl, renderApp } from "#/test/app";
import { json, later, problem, stubFetch } from "#/test/fetch";
import { signedIn } from "#/test/org-chart";
import { administrator, catalog, role } from "#/test/roles";
import fr from "../../../messages/fr.json";
import type { Role } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const auditor = role("Auditeur", ["audit.read", "audit.verify"], {
	description: "Consulte tout, ne change rien.",
	templateKey: "auditor",
});
const reader = role("Lecteur");
const bank = [administrator, auditor, reader];

/** The API with these roles, two at a time whatever the page asks. `refuse` answers a request for the list instead, when it returns something. */
function serve(
	roles: Role[] = bank,
	refuse: (cursor: string | null) => Response | undefined = () => undefined,
) {
	return stubFetch(({ path }) => {
		const { pathname, searchParams } = new URL(path, "http://sgc.test");
		if (pathname === "/bff/user") {
			return json(200, signedIn(["access.roles.read"]));
		}
		if (pathname === "/api/v1/access/permissions") {
			return json(200, { items: catalog });
		}
		if (pathname === "/api/v1/access/roles") {
			const cursor = searchParams.get("cursor");
			const refusal = refuse(cursor);
			if (refusal) return later(refusal);
			const from = Number(cursor ?? 0);
			return later(
				json(200, {
					items: roles.slice(from, from + 2),
					nextCursor: from + 2 < roles.length ? String(from + 2) : null,
				}),
			);
		}
		const id = pathname.split("/").at(-1);
		const one = roles.find((candidate) => candidate.id === id);
		return one ? json(200, one) : problem(404, "access.role.not_found");
	});
}

const main = () => within(screen.getByRole("main"));
const opened = (name: string) =>
	screen.findByRole("link", { name }, { timeout: 5000 });
const rows = () =>
	main()
		.getAllByRole("listitem")
		.map((item) =>
			[...item.querySelectorAll("a, p")].map(({ textContent }) => textContent),
		);

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("the roles", () => {
	it("show with what each is for and how many permissions it gives", async () => {
		serve();
		renderApp("/roles");
		await opened("Auditeur");

		expect(rows()).toEqual([
			["Administrateur", administrator.description, fr.roles_everyPermission],
			[
				"Auditeur",
				auditor.description,
				fr.roles_permissionCount.replace("{count}", "2"),
			],
			["Lecteur", fr.roles_noPermission],
		]);
	});

	it("are all there, whatever the number of pages, asked for one after the other", async () => {
		const many = Array.from({ length: 7 }, (_, index) => role(`Rôle ${index}`));
		const sent = serve(many);
		renderApp("/roles");
		await opened("Rôle 6");

		expect(rows().map(([name]) => name)).toEqual(many.map(({ name }) => name));
		expect(
			sent
				.map(({ path }) => path)
				.filter((path) => path.startsWith("/api/v1/access/roles")),
		).toEqual([
			"/api/v1/access/roles?pageSize=100",
			"/api/v1/access/roles?pageSize=100&cursor=2",
			"/api/v1/access/roles?pageSize=100&cursor=4",
			"/api/v1/access/roles?pageSize=100&cursor=6",
		]);
	});

	it("lead to the page of each, and back", async () => {
		serve();
		renderApp("/roles");
		fireEvent.click(await opened("Auditeur"));

		const title = await screen.findByRole(
			"heading",
			{ level: 2, name: "Auditeur" },
			{ timeout: 5000 },
		);
		expect(currentUrl()).toBe("/roles/auditeur");
		// The link that led there is gone: a screen reader reads the role's name.
		await waitFor(() => expect(document.activeElement).toBe(title));

		fireEvent.click(screen.getByRole("link", { name: fr.roles_all }));
		const next = await opened("Lecteur");
		expect(currentUrl()).toBe("/roles");
		fireEvent.click(next);
		await screen.findByRole("heading", { level: 2, name: "Lecteur" });
		expect(screen.queryByText("Auditeur")).toBeNull();
	});

	it("don't show in part when one of their pages can't be read, and can be asked for again", async () => {
		let down = true;
		serve(bank, (cursor) =>
			down && cursor === "2" ? problem(400, "http.bad_request") : undefined,
		);
		renderApp("/roles");

		const retry = await screen.findByRole(
			"button",
			{ name: fr.c_retry },
			{ timeout: 5000 },
		);
		main().getByText(fr.err_http_bad_request);
		// The list says it, not the page's own error.
		expect(screen.queryByText(fr.page_errorTitle)).toBeNull();
		expect(screen.queryByRole("link", { name: "Auditeur" })).toBeNull();

		down = false;
		fireEvent.click(retry);
		await opened("Lecteur");
		expect(rows()).toHaveLength(3);
	});
});
