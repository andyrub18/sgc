import {
	cleanup,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { Permission } from "#/features/session/permissions";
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
import { json, problem, stubFetch } from "#/test/fetch";
import { signedIn, unit } from "#/test/org-chart";
import fr from "../../../messages/fr.json";
import type { User } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const admin: Permission[] = [
	"identity.users.read",
	"identity.users.manage",
	"organization.assignments.manage",
];
const units = [
	unit("pv", null, "Agence de Pétion-Ville", { canManageAssignments: true }),
	unit("cap", null, "Agence du Cap-Haïtien"),
];
const position = (id: string, title: string, unitId: string) => ({
	id,
	code: id.toUpperCase(),
	title,
	unit: units.find((candidate) => candidate.id === unitId),
	isHead: false,
	reportsTo: null,
	status: "active",
	current: [],
	future: [],
	past: [],
	reports: [],
});

type Answers = {
	permissions?: Permission[];
	/** Refuses the invitation, or the position, when they return something. */
	invite?: () => Response | Promise<Response> | undefined;
	assign?: () => Response | undefined;
};

/** The API, with the user it invites. `changes` keeps what it was asked to change, in order. */
function serve({
	permissions = admin,
	invite = () => undefined,
	assign = () => undefined,
}: Answers = {}) {
	const positions = [
		position("dir", "Directrice d'agence", "pv"),
		position("cai", "Caissière", "pv"),
		position("con", "Conseiller", "cap"),
	];
	const invited: User[] = [];
	const changes: [path: string, body: unknown][] = [];
	stubFetch(async ({ method, path, request }) => {
		const { pathname } = new URL(path, "http://sgc.test");
		const id = pathname.split("/").at(-1);
		if (method === "POST") {
			const body = await request.json();
			changes.push([pathname, body]);
			if (pathname === "/api/v1/users/invitations") {
				const refusal = await invite();
				if (refusal) return refusal;
				invited.push({
					id: "marie",
					displayName: `${body.firstName} ${body.lastName}`,
					email: body.email,
					status: "invited",
					lastSignedInAt: null,
					invitation: {
						state: "sending",
						requestedAt: "2026-12-28T15:00:00Z",
						emailSentAt: null,
					},
					positions: [],
				});
				return json(201, { id: "marie" });
			}
			return assign() ?? json(201, { id: "a1" });
		}
		if (pathname === "/bff/user") return json(200, signedIn(permissions));
		if (pathname === "/api/v1/users/marie") return json(200, invited[0]);
		if (pathname === "/api/v1/organization/units") {
			return json(200, { items: units, canManageTopLevel: false });
		}
		if (pathname === "/api/v1/organization/positions") {
			return json(200, { items: positions, nextCursor: null });
		}
		if (pathname.startsWith("/api/v1/organization/positions/")) {
			const found = positions.find((candidate) => candidate.id === id);
			return found
				? json(200, found)
				: problem(404, "organization.position.not_found");
		}
		return json(200, { items: [], nextCursor: null });
	});
	return { positions, changes };
}

const invitations = "/api/v1/users/invitations";
const assignments = "/api/v1/organization/positions/dir/assignments";

const open = async () => {
	renderApp("/users");
	await screen.findByRole(
		"button",
		{ name: fr.users_invite },
		{ timeout: 5000 },
	);
	return openDialog(fr.users_invite);
};
/** Marie, as step 5 of the exit demo invites her. */
const fill = () => {
	type(fr.users_email, " marie.joseph@demo.test ");
	type(fr.users_firstName, " Marie");
	type(fr.users_lastName, " Joseph");
};
const send = () => submit(fr.users_inviteSubmit);
const dialog = () => within(screen.getByRole("dialog"));
const onHerPage = () =>
	screen.findByRole("heading", { level: 2, name: "Marie Joseph" });
const missing = fr.users_positionMissing.replace("{name}", "Marie Joseph");

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("inviting a user", () => {
	it("sends their address, their names and their language, then shows their page", async () => {
		const { changes } = serve();
		await open();
		fill();
		type(fr.users_language, "ht");
		send();

		const name = await onHerPage();
		expect(currentUrl()).toBe("/users/marie");
		expect(screen.queryByRole("dialog")).toBeNull();
		// The dialog is gone, with its button: a screen reader reads whose page it is.
		await waitFor(() => expect(document.activeElement).toBe(name));
		screen.getByText(fr.users_sending);
		expect(changes).toEqual([
			[
				invitations,
				{
					email: "marie.joseph@demo.test",
					firstName: "Marie",
					lastName: "Joseph",
					language: "ht",
				},
			],
		]);
	});

	it("leaves the language to the organization, unless one is chosen", async () => {
		const { changes } = serve();
		await open();
		fill();
		send();

		await onHerPage();
		expect(changes[0][1]).toMatchObject({ language: null });
	});

	it("gives them their position from now on, once they're invited", async () => {
		const { changes } = serve();
		await open();
		fill();
		await choose(fr.users_position, "Directrice");
		send();

		await onHerPage();
		expect(changes.map(([path]) => path)).toEqual([invitations, assignments]);
		expect(changes[1][1]).toEqual({
			userId: "marie",
			kind: "primary",
			replacePrimary: false,
		});
	});

	it("says what is missing, and sends nothing", async () => {
		const { changes } = serve();
		await open();
		type(fr.users_firstName, "Marie (RH)");
		send();

		await waitFor(() =>
			expect(document.activeElement).toBe(field(fr.users_email)),
		);
		expect(description(field(fr.users_email))).toEqual([
			fr.err_validation_required,
		]);
		expect(description(field(fr.users_firstName))).toEqual([
			fr.err_validation_format,
		]);
		expect(description(field(fr.users_lastName))).toEqual([
			fr.err_validation_required,
		]);
		expect(changes).toEqual([]);
	});

	it("doesn't offer a position to whoever can give none", async () => {
		serve({ permissions: ["identity.users.read", "identity.users.manage"] });
		await open();

		expect(dialog().queryByRole("combobox", { name: fr.users_position })).toBe(
			null,
		);
	});

	it("can't be done without the permission", async () => {
		serve({ permissions: ["identity.users.read"] });
		renderApp("/users");
		await screen.findByRole("searchbox", {}, { timeout: 5000 });

		expect(screen.queryByRole("button", { name: fr.users_invite })).toBeNull();
	});
});

describe("an invitation that is refused", () => {
	it.each([
		[
			"identity.user.email_taken",
			fr.users_email,
			fr.err_identity_user_email_taken,
		],
		[
			"identity.invitation.language_not_enabled",
			fr.users_language,
			fr.err_identity_invitation_language_not_enabled,
		],
	])("says so next to the field it's about (%s)", async (code, label, message) => {
		const { changes } = serve({ invite: () => problem(409, code) });
		await open();
		fill();
		await choose(fr.users_position, "Directrice");
		send();

		await waitFor(() => expect(description(field(label)).at(-1)).toBe(message));
		await waitFor(() => expect(document.activeElement).toBe(field(label)));
		// No position without its user, and what was typed is still there.
		expect(changes).toHaveLength(1);
		expect(field(fr.users_firstName).value).toBe(" Marie");
	});

	it("says so under the form otherwise, and can be sent again", async () => {
		let down = true;
		const { changes } = serve({
			invite: () =>
				down ? problem(503, "identity.provider.unavailable") : undefined,
		});
		await open();
		fill();
		send();

		const alert = await dialog().findByRole("alert");
		expect(alert.textContent).toBe(fr.err_identity_provider_unavailable);
		down = false;
		send();

		await onHerPage();
		expect(changes).toHaveLength(2);
	});

	it("isn't about the position when it's the invitation that isn't allowed", async () => {
		serve({
			invite: () => problem(403, "authorization.permission_missing"),
		});
		await open();
		fill();
		await choose(fr.users_position, "Directrice");
		send();

		const alert = await dialog().findByRole("alert");
		expect(alert.textContent).toBe(fr.err_authorization_permission_missing);
		expect(picker(fr.users_position).getAttribute("aria-invalid")).toBe(
			"false",
		);
	});
});

describe("a position that is refused", () => {
	it("stops the invitation when the user can't give it", async () => {
		const { changes } = serve();
		await open();
		fill();
		await choose(fr.users_position, "Conseiller");
		send();

		await waitFor(() =>
			expect(description(picker(fr.users_position)).at(-1)).toBe(
				fr.err_authorization_permission_missing,
			),
		);
		expect(changes).toEqual([]);
		// Everything can still be changed: nobody is invited.
		await choose(fr.users_position, "Directrice");
		send();
		await onHerPage();
		expect(changes).toHaveLength(2);
	});

	it.each([
		[
			"was archived",
			(all: { status: string }[]) => {
				all[0].status = "archived";
			},
			fr.err_organization_position_archived,
		],
		[
			"is gone",
			(all: unknown[]) => {
				all.shift();
			},
			fr.err_organization_position_not_found,
		],
	] as const)("stops the invitation when it %s meanwhile", async (_, change, message) => {
		const { positions, changes } = serve();
		await open();
		fill();
		await choose(fr.users_position, "Directrice");
		change(positions);
		send();

		await waitFor(() =>
			expect(description(picker(fr.users_position)).at(-1)).toBe(message),
		);
		expect(changes).toEqual([]);
	});

	it("after the invitation leaves only the position to try again", async () => {
		let refused = true;
		const { changes } = serve({
			assign: () =>
				refused ? problem(409, "organization.position.archived") : undefined,
		});
		await open();
		fill();
		await choose(fr.users_position, "Directrice");
		send();

		await waitFor(() =>
			expect(dialog().getByText(missing).getAttribute("role")).toBe("status"),
		);
		expect(screen.queryByLabelText(fr.users_email)).toBeNull();
		// Nothing left to cancel.
		expect(dialog().queryByRole("button", { name: fr.c_cancel })).toBeNull();
		expect(document.activeElement).toBe(picker(fr.users_position));
		expect(description(picker(fr.users_position))).toEqual([
			fr.err_organization_position_archived,
		]);

		// As it is: someone else may have made it possible.
		submit(fr.users_givePosition);
		await waitFor(() => expect(changes).toHaveLength(3));
		await waitFor(() =>
			expect(description(picker(fr.users_position))).toEqual([
				fr.err_organization_position_archived,
			]),
		);

		// None: there would be nothing to send.
		fireEvent.click(screen.getByRole("button", { name: fr.picker_clear }));
		submit(fr.users_givePosition);
		await waitFor(() =>
			expect(description(picker(fr.users_position))).toEqual([
				fr.err_validation_required,
			]),
		);

		refused = false;
		await choose(fr.users_position, "Caissière");
		submit(fr.users_givePosition);

		await onHerPage();
		expect(changes.map(([path]) => path)).toEqual([
			invitations,
			assignments,
			assignments,
			"/api/v1/organization/positions/cai/assignments",
		]);
	});

	it("because they hold it already, which someone else may have done", async () => {
		serve({
			assign: () => problem(409, "organization.assignment.already_holder"),
		});
		await open();
		fill();
		await choose(fr.users_position, "Directrice");
		send();

		await dialog().findByText(missing);
		expect(description(picker(fr.users_position))).toEqual([
			fr.err_organization_assignment_already_holder,
		]);
	});

	it("says why under the form when it isn't about the position itself", async () => {
		serve({ assign: () => problem(500, "http.internal_server_error") });
		await open();
		fill();
		await choose(fr.users_position, "Directrice");
		send();

		await dialog().findByText(missing);
		expect(dialog().getByRole("alert").textContent).toBe(
			fr.err_http_internal_server_error,
		);
		expect(document.activeElement).toBe(
			dialog().getByRole("button", { name: fr.users_givePosition }),
		);
	});

	it.each([
		["its button", () => dialog().getAllByRole("button", { name: fr.c_close })],
		["Escape", () => null],
	])("can be left for later, with %s: the invitation has gone out", async (_, buttons) => {
		serve({ assign: () => problem(409, "organization.position.archived") });
		await open();
		fill();
		await choose(fr.users_position, "Directrice");
		send();
		await dialog().findByText(missing);

		const button = buttons()?.at(-1);
		if (button) fireEvent.click(button);
		else fireEvent.keyDown(document.body, { key: "Escape" });

		await onHerPage();
		await dialogClosed();
	});
});

describe("the dialog", () => {
	it("doesn't show the last refusal while it tries again", async () => {
		let answer = (_: Response) => {};
		let tries = 0;
		serve({
			invite: () => {
				tries += 1;
				return tries === 1
					? problem(503, "identity.provider.unavailable")
					: new Promise<Response>((resolve) => {
							answer = resolve;
						});
			},
		});
		await open();
		fill();
		send();
		await dialog().findByRole("alert");

		send();
		await waitFor(() => expect(tries).toBe(2));
		expect(dialog().queryByRole("alert")).toBeNull();

		answer(problem(503, "identity.provider.unavailable"));
		await dialog().findByRole("alert");
	});

	it("closed before the answer, leaves the user where they are", async () => {
		let answer = () => {};
		const { changes } = serve({
			invite: () =>
				new Promise((resolve) => {
					answer = () => resolve(json(201, { id: "marie" }));
				}),
		});
		const opener = await open();
		fill();
		await choose(fr.users_position, "Directrice");
		send();
		await waitFor(() => expect(changes).toHaveLength(1));

		submit(fr.c_cancel);
		await dialogClosed();
		answer();

		// She still gets the position that was asked for.
		await waitFor(() => expect(changes).toHaveLength(2));
		await new Promise((resolve) => setTimeout(resolve, 50));
		expect(currentUrl()).toBe("/users");
		expect(document.activeElement).toBe(opener);
	});

	itFollowsTheKeyboard(async () => {
		serve();
		return open().then((opener) => {
			fireEvent.keyDown(document.body, { key: "Escape" });
			return opener;
		});
	});
});
