import {
	cleanup,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { UserAssignment } from "#/features/organization/queries";
import { type RoleAssignment, roleKeys } from "#/features/roles/queries";
import type { Permission } from "#/features/session/permissions";
import { formatDateTime } from "#/lib/format";
import { renderApp } from "#/test/app";
import {
	description,
	dialogClosed,
	itFollowsTheKeyboard,
	openDialog,
	submit,
} from "#/test/dialog";
import { json, problem, type SentRequest, stubFetch } from "#/test/fetch";
import { signedIn } from "#/test/org-chart";
import fr from "../../../messages/fr.json";
import { sendingInterval, type User } from "./queries";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const start = "2026-12-01T13:00:00Z";
const later = "2027-01-31T22:00:00Z";
const at = (iso: string) => formatDateTime(iso, "fr", "short");
const pv = { id: "pv", code: "PV", name: "Pétion-Ville" };
const director = { id: "pv-dir", code: "DIR", title: "Directrice d'agence" };
const cashier = { id: "pv-cai", code: "CAI", title: "Caissière" };

const marie: User = {
	id: "marie",
	displayName: "Marie Joseph",
	email: "marie@example.org",
	status: "active",
	lastSignedInAt: "2026-12-28T14:05:00Z",
	invitation: null,
	positions: [
		{ assignmentId: "a1", position: director, unit: pv, kind: "primary" },
	],
};

const assignment = (
	id: string,
	position: UserAssignment["position"],
	state: UserAssignment["state"],
	rest: Partial<UserAssignment> = {},
): UserAssignment => ({
	id,
	position,
	unit: pv,
	kind: "primary",
	startsAt: start,
	endsAt: null,
	state,
	...rest,
});

const role = (
	name: string,
	principal: "user" | "position",
	rest: Partial<RoleAssignment> = {},
): RoleAssignment => ({
	id: `assignment-${name}`,
	role: { id: `role-${name}`, name },
	principal: {
		type: principal,
		id: "x",
		name: "x",
		code: null,
		unit: null,
		isInactive: false,
	},
	unit: null,
	includeSubUnits: false,
	validFrom: start,
	validTo: null,
	state: "current",
	ineffectivePermissions: [],
	...rest,
});

type Api = {
	user?: () => Response;
	assignments?: () => Response;
	/** The roles of the user (`user marie`) and of each position (`position pv-dir`). */
	roles?: (of: string) => Response | Promise<Response>;
	/** Answers a change to the user: `deactivate`, `reactivate` or `resend`. */
	change?: (what: string) => Response;
	permissions?: Permission[];
};

const list = (items: unknown[]) => json(200, { items, nextCursor: null });

function serve({
	user = () => json(200, marie),
	assignments = () => list([]),
	roles = () => list([]),
	change = () => new Response(null, { status: 204 }),
	permissions = ["identity.users.read", "access.roles.read"],
}: Api = {}): SentRequest[] {
	return stubFetch(({ method, path }) => {
		const { pathname, searchParams } = new URL(path, "http://sgc.test");
		if (method === "POST") return change(pathname.split("/").at(-1) ?? "");
		switch (pathname) {
			case "/bff/user":
				return json(200, signedIn(permissions));
			case "/api/v1/users/marie":
				return user();
			case "/api/v1/users/jean":
				return json(200, { ...marie, id: "jean", displayName: "Jean Pierre" });
			case "/api/v1/organization/assignments":
				return assignments();
			case "/api/v1/access/role-assignments":
				return roles(
					`${searchParams.get("principalType")} ${searchParams.get("principalId")}`,
				);
			default:
				return list([]);
		}
	});
}

const open = async () => {
	const app = renderApp("/users/marie");
	await screen.findByRole(
		"heading",
		{ level: 2, name: "Marie Joseph" },
		{ timeout: 5000 },
	);
	return app;
};
const section = (name: string) =>
	within(screen.getByRole("region", { name }) as HTMLElement);
const positions = () => section(fr.organization_positions);
const roles = () => section(fr.nav_roles);
const texts = (item: HTMLElement) =>
	[...item.querySelectorAll("a, span, p")]
		.filter(({ children }) => children.length === 0)
		.map(({ textContent }) => textContent);

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("a user's page", () => {
	it("shows their address, their status and their last sign-in", async () => {
		serve();
		await open();

		screen.getByText("marie@example.org");
		screen.getByText(fr.users_active);
		screen.getByText(at("2026-12-28T14:05:00Z"));
		expect(screen.queryByText(fr.users_invitation)).toBeNull();
		expect(screen.queryByText(fr.users_deactivatedNote)).toBeNull();
		expect(
			screen.getByRole("link", { name: fr.users_all }).getAttribute("href"),
		).toBe("/users");
	});

	it("says what becomes of a deactivated user", async () => {
		serve({ user: () => json(200, { ...marie, status: "deactivated" }) });
		await open();

		screen.getByText(fr.organization_deactivated);
		screen.getByText(fr.users_deactivatedNote);
	});

	it("says that there's no such user", async () => {
		serve({ user: () => problem(404, "identity.user.unknown") });
		renderApp("/users/marie");

		await screen.findByText(
			fr.err_identity_user_unknown,
			{},
			{ timeout: 5000 },
		);
	});
});

describe("the invitation of someone who hasn't signed in", () => {
	const invited = (invitation: User["invitation"]): User => ({
		...marie,
		status: "invited",
		lastSignedInAt: null,
		invitation,
	});
	const requestedAt = "2026-12-28T15:00:00Z";
	const emailSentAt = "2026-12-28T15:04:00Z";
	const invitationText = () =>
		screen.getByText(fr.users_invitation).nextElementSibling?.textContent;

	it.each([
		["sent", { requestedAt, emailSentAt }, fr.users_sentOn, emailSentAt],
		[
			"sending",
			{ requestedAt, emailSentAt: null },
			fr.users_sendingSince,
			requestedAt,
		],
		[
			"notSent",
			{ requestedAt, emailSentAt: null },
			fr.users_notSentSince,
			requestedAt,
		],
	] as const)("says where its email stands, as the API says it (%s)", async (state, dates, text, date) => {
		serve({ user: () => json(200, invited({ state, ...dates })) });
		await open();

		screen.getByText(fr.users_never);
		expect(invitationText()).toBe(text.replace("{date}", at(date)));
	});

	it("says neither when SGC doesn't know", async () => {
		serve({
			user: () =>
				json(
					200,
					invited({ state: "unknown", requestedAt: null, emailSentAt: null }),
				),
		});
		await open();

		screen.getByText(fr.users_invited);
		expect(screen.queryByText(fr.users_invitation)).toBeNull();
		expect(screen.queryByText(fr.users_notSent)).toBeNull();
	});

	it("follows an email on its way until it has left, then stops asking", async () => {
		const answers = [
			invited({ state: "sending", requestedAt, emailSentAt: null }),
			invited({ state: "sending", requestedAt, emailSentAt: null }),
			invited({ state: "sent", requestedAt, emailSentAt }),
		];
		const sent = serve({
			user: () => json(200, answers.length > 1 ? answers.shift() : answers[0]),
		});
		const asked = () =>
			sent.filter(({ path }) => path === "/api/v1/users/marie").length;
		vi.useFakeTimers({ shouldAdvanceTime: true });
		try {
			await open();
			expect(asked()).toBe(1);
			// A screen reader reads what replaces it.
			expect(screen.getByRole("status").textContent).toBe(invitationText());

			await vi.advanceTimersByTimeAsync(sendingInterval);
			await vi.advanceTimersByTimeAsync(sendingInterval);
			await waitFor(() =>
				expect(invitationText()).toBe(
					fr.users_sentOn.replace("{date}", at(emailSentAt)),
				),
			);
			const last = asked();
			await vi.advanceTimersByTimeAsync(sendingInterval * 4);
			expect(asked()).toBe(last);
		} finally {
			vi.useRealTimers();
		}
	});
});

describe("what an administrator does to a user", () => {
	const admin: Permission[] = ["identity.users.read", "identity.users.manage"];
	const invitation: User["invitation"] = {
		state: "notSent",
		requestedAt: start,
		emailSentAt: null,
	};
	/** The API with a user that it changes, as SGC does. `refuse` is the code of a change it refuses. */
	function serveUser(user: User, refuse?: string) {
		let now = user;
		const changed: string[] = [];
		serve({
			permissions: admin,
			user: () => json(200, now),
			change: (what) => {
				changed.push(what);
				if (refuse) return problem(409, refuse);
				if (what === "deactivate") {
					now = { ...now, status: "deactivated", invitation: null };
				} else if (what === "reactivate") {
					now = { ...user, status: user.lastSignedInAt ? "active" : "invited" };
				} else {
					now = {
						...now,
						invitation: {
							state: "sending",
							requestedAt: later,
							emailSentAt: null,
						},
					};
				}
				return new Response(null, { status: 204 });
			},
		});
		return changed;
	}
	const button = (name: string) => screen.getByRole("button", { name });
	const text = () => description(screen.getByRole("dialog")).join("");
	const title = (message: string) => message.replace("{name}", "Marie Joseph");

	it("isn't offered to whoever only reads", async () => {
		serve({
			user: () => json(200, { ...marie, status: "invited", invitation }),
		});
		await open();
		// The page was opened by its address: the reading starts at its top, as everywhere.
		expect(document.activeElement).toBe(document.body);

		expect(screen.queryByRole("button", { name: fr.users_resend })).toBeNull();
		expect(
			screen.queryByRole("button", { name: fr.users_deactivate }),
		).toBeNull();
	});

	it("deactivates, once the positions they keep have shown", async () => {
		const changed = serveUser({
			...marie,
			positions: [
				...marie.positions,
				{ assignmentId: "a2", position: cashier, unit: pv, kind: "acting" },
			],
		});
		await open();
		expect(screen.queryByRole("button", { name: fr.users_resend })).toBeNull();
		await openDialog(fr.users_deactivate);

		screen.getByRole("dialog", { name: title(fr.users_deactivateTitle) });
		expect(text()).toBe(
			[
				fr.users_deactivateText,
				fr.users_deactivateKeeps,
				director.title,
				pv.name,
				cashier.title,
				fr.organization_acting,
				pv.name,
			].join(""),
		);
		expect(changed).toEqual([]);
		submit(fr.users_deactivate);

		await dialogClosed();
		expect(changed).toEqual(["deactivate"]);
		screen.getByText(fr.organization_deactivated);
		screen.getByText(fr.users_deactivatedNote);
		// The same button, which now does the opposite.
		expect(document.activeElement).toBe(button(fr.users_reactivate));
	});

	it("withdraws the invitation of someone who never signed in", async () => {
		serveUser({
			...marie,
			status: "invited",
			lastSignedInAt: null,
			invitation,
			positions: [],
		});
		await open();
		await openDialog(fr.users_deactivate);

		expect(text()).toBe(fr.users_deactivateInvited);
		submit(fr.users_deactivate);
		await dialogClosed();
		expect(screen.queryByRole("button", { name: fr.users_resend })).toBeNull();
	});

	it.each([
		["identity.user.self_deactivation", fr.err_identity_user_self_deactivation],
		["identity.user.last_tenant_admin", fr.err_identity_user_last_tenant_admin],
	])("says why someone can't be deactivated (%s)", async (code, message) => {
		serveUser(marie, code);
		await open();
		await openDialog(fr.users_deactivate);
		expect(text()).toContain(fr.users_deactivateKeeps + director.title);
		submit(fr.users_deactivate);

		expect((await screen.findByRole("alert")).textContent).toBe(message);
		screen.getByRole("dialog");
		screen.getByText(fr.users_active);
	});

	it.each([
		{
			code: "identity.user.already_deactivated",
			message: fr.err_identity_user_already_deactivated,
			before: "active",
			after: "deactivated",
			action: fr.users_deactivate,
			heading: fr.users_deactivateTitle,
			shown: fr.organization_deactivated,
		},
		{
			code: "identity.user.not_deactivated",
			message: fr.err_identity_user_not_deactivated,
			before: "deactivated",
			after: "active",
			action: fr.users_reactivate,
			heading: fr.users_reactivateTitle,
			shown: fr.users_active,
		},
	] as const)("says that someone else did it first, and shows it behind ($code)", async ({
		code,
		message,
		before,
		after,
		action,
		heading,
		shown,
	}) => {
		let status: User["status"] = before;
		serve({
			permissions: admin,
			user: () => json(200, { ...marie, status }),
			change: () => {
				status = after;
				return problem(409, code);
			},
		});
		await open();
		await openDialog(action);
		submit(action);

		expect((await screen.findByRole("alert")).textContent).toBe(message);
		await screen.findByText(shown);
		// Still the same dialog, not the opposite one.
		screen.getByRole("dialog", { name: title(heading) });
	});

	it.each([
		["2026-12-28T14:05:00Z", fr.users_reactivateText, fr.users_active],
		[null, fr.users_reactivateInvited, fr.users_invited],
	])("reactivates (last sign-in: %s)", async (lastSignedInAt, expected, status) => {
		const changed = serveUser({
			...marie,
			status: "deactivated",
			lastSignedInAt,
		});
		await open();
		await openDialog(fr.users_reactivate);

		screen.getByRole("dialog", { name: title(fr.users_reactivateTitle) });
		// Their positions show in the page: nothing happens to them.
		expect(text()).toBe(expected);
		submit(fr.users_reactivate);

		await dialogClosed();
		expect(changed).toEqual(["reactivate"]);
		screen.getByText(status);
		expect(document.activeElement).toBe(button(fr.users_deactivate));
	});

	it("sends the invitation again, once", async () => {
		const changed = serveUser({
			...marie,
			status: "invited",
			lastSignedInAt: null,
			invitation,
		});
		await open();
		expect(button(fr.users_resend).getAttribute("aria-disabled")).toBe("false");

		button(fr.users_resend).focus();
		fireEvent.click(button(fr.users_resend));

		await waitFor(() =>
			expect(screen.getByRole("status").textContent).toBe(
				fr.users_sendingSince.replace("{date}", at(later)),
			),
		);
		// Not while that one is on its way. The button stays, and the focus with it.
		await waitFor(() =>
			expect(button(fr.users_resend).getAttribute("aria-disabled")).toBe(
				"true",
			),
		);
		fireEvent.click(button(fr.users_resend));
		expect(document.activeElement).toBe(button(fr.users_resend));
		await new Promise((resolve) => setTimeout(resolve, 20));
		expect(changed).toEqual(["resend"]);
	});

	it("says why the invitation can't be sent again", async () => {
		serveUser(
			{ ...marie, status: "invited", lastSignedInAt: null, invitation },
			"identity.invitation.not_pending",
		);
		await open();
		fireEvent.click(button(fr.users_resend));

		expect((await screen.findByRole("alert")).textContent).toBe(
			fr.err_identity_invitation_not_pending,
		);
	});

	describe("the confirmation", () => {
		itFollowsTheKeyboard(async () => {
			serveUser(marie);
			await open();
			return button(fr.users_deactivate);
		});
	});
});

describe("a user's positions", () => {
	it("are those they hold, then those to come, each with a link to the org chart", async () => {
		serve({
			// The API gives the latest start first.
			assignments: () =>
				list([
					assignment("a4", cashier, "future", {
						startsAt: "2027-03-01T13:00:00Z",
					}),
					assignment("a3", director, "future", {
						startsAt: later,
						kind: "acting",
					}),
					assignment("a1", director, "current"),
					assignment("a0", cashier, "past", { endsAt: later }),
				]),
		});
		await open();
		await positions().findAllByRole("listitem");

		const [current, soon, last] = positions().getAllByRole("listitem");
		expect(texts(current)).toEqual([
			director.title,
			pv.name,
			fr.organization_since.replace("{start}", at(start)),
		]);
		expect(texts(soon)).toEqual([
			director.title,
			fr.organization_acting,
			fr.organization_upcoming,
			pv.name,
			fr.organization_from.replace("{start}", at(later)),
		]);
		expect(texts(last)[0]).toBe(cashier.title);
		expect(within(current).getByRole("link").getAttribute("href")).toBe(
			"/organization?unit=pv&position=pv-dir",
		);
	});

	it("hold the past ones apart", async () => {
		serve({
			assignments: () =>
				list([assignment("a0", cashier, "past", { endsAt: later })]),
		});
		await open();

		await positions().findByText(fr.users_noPosition);
		const past = positions()
			.getByText(
				(text) =>
					text.replaceAll("\u00a0", " ") ===
					fr.users_pastPositions
						.replaceAll("\u00a0", " ")
						.replace("{count}", "1"),
			)
			.closest("details");
		expect(past?.open).toBe(false);
		expect(past?.textContent).toContain(cashier.title);
	});

	it("show closed again for the next user", async () => {
		serve({
			assignments: () =>
				list([assignment("a0", cashier, "past", { endsAt: later })]),
		});
		const { router } = await open();
		const past = () => positions().findByRole("group");
		((await past()) as HTMLDetailsElement).open = true;

		await router.navigate({
			to: "/users/$userId",
			params: { userId: "jean" },
		});

		await screen.findByRole("heading", { level: 2, name: "Jean Pierre" });
		expect(((await past()) as HTMLDetailsElement).open).toBe(false);
	});

	it("say why they can't be loaded, without hiding the rest", async () => {
		let down = true;
		serve({
			assignments: () => (down ? problem(400, "http.bad_request") : list([])),
		});
		await open();

		await positions().findByText(fr.err_http_bad_request);
		down = false;
		fireEvent.click(positions().getByRole("button", { name: fr.c_retry }));
		await positions().findByText(fr.users_noPosition);
		// Nothing past: nothing to open.
		expect(positions().queryByRole("group")).toBeNull();
	});
});

describe("a user's roles", () => {
	const byPrincipal: Record<string, RoleAssignment[]> = {
		"user marie": [
			role("Lecteur", "user", { state: "future", validFrom: later }),
			role("Auditeur", "user", { validTo: later }),
			role("Ancien rôle", "user", { state: "past", validTo: start }),
		],
		"position pv-dir": [
			role("Responsable d'agence", "position", {
				unit: pv,
				includeSubUnits: true,
				ineffectivePermissions: ["audit.read"],
			}),
		],
	};

	it("are their own and those their positions give, each with where it counts", async () => {
		serve({ roles: (of) => list(byPrincipal[of] ?? []) });
		await open();
		await roles().findByText("Responsable d'agence");
		const noEffect = fr.roles_noEffect.replace(
			"{permissions}",
			fr.permission_audit_read,
		);
		await roles().findByText(noEffect);

		const [own, given, soon] = roles().getAllByRole("listitem");
		expect(texts(own)).toEqual([
			"Auditeur",
			fr.roles_everywhere,
			fr.roles_toPerson,
			fr.organization_period
				.replace("{start}", at(start))
				.replace("{end}", at(later)),
		]);
		expect(texts(given)).toEqual([
			"Responsable d'agence",
			fr.roles_inUnitAndBelow.replace("{unit}", pv.name),
			noEffect,
			fr.roles_toPosition.replace("{position}", director.title),
			fr.organization_since.replace("{start}", at(start)),
		]);
		expect(texts(soon)).toEqual([
			"Lecteur",
			fr.organization_upcoming,
			fr.roles_everywhere,
			fr.roles_toPerson,
			fr.organization_from.replace("{start}", at(later)),
		]);
		expect(roles().getByText("Ancien rôle").closest("details")?.open).toBe(
			false,
		);
	});

	it("each lead to the role's page", async () => {
		serve({ roles: (of) => list(byPrincipal[of] ?? []) });
		await open();
		await roles().findByText("Responsable d'agence");

		expect(
			roles()
				.getAllByRole("link")
				.map((link) => decodeURI(link.getAttribute("href") ?? "")),
		).toEqual([
			"/roles/role-Auditeur",
			"/roles/role-Responsable d'agence",
			"/roles/role-Lecteur",
			"/roles/role-Ancien rôle",
		]);
	});

	it("say when there's none", async () => {
		serve();
		await open();

		await roles().findByText(fr.users_noRoles);
		expect(roles().queryByRole("group")).toBeNull();
	});

	it("wait for each other", async () => {
		let answer = () => {};
		serve({
			roles: (of) =>
				of.startsWith("user")
					? list(byPrincipal[of])
					: new Promise((resolve) => {
							answer = () => resolve(list(byPrincipal[of]));
						}),
		});
		const { queryClient } = await open();
		await waitFor(() =>
			expect(
				queryClient.getQueryData(roleKeys.of("user", "marie")),
			).toBeDefined(),
		);
		await positions().findByText(fr.users_noPosition);
		expect(roles().queryByText("Auditeur")).toBeNull();

		answer();

		await roles().findByText("Responsable d'agence");
		roles().getByText("Auditeur");
	});

	it("are all there, or none: a list without a position's would look complete", async () => {
		let down = true;
		serve({
			roles: (of) =>
				down && of.startsWith("position")
					? problem(400, "http.bad_request")
					: list(byPrincipal[of] ?? []),
		});
		await open();

		await roles().findByText(fr.err_http_bad_request);
		expect(roles().queryByText("Auditeur")).toBeNull();
		down = false;
		fireEvent.click(roles().getByRole("button", { name: fr.c_retry }));

		await roles().findByText("Responsable d'agence");
		roles().getByText("Auditeur");
	});

	it("aren't asked for, nor shown, without the permission", async () => {
		const sent = serve({ permissions: ["identity.users.read"] });
		await open();
		await positions().findByText(fr.users_noPosition);

		expect(screen.queryByRole("region", { name: fr.nav_roles })).toBeNull();
		expect(
			sent.filter(({ path }) => path.startsWith("/api/v1/access")),
		).toEqual([]);
	});
});
