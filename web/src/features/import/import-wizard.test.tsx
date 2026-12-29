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
import {
	formParts,
	json,
	later,
	problem,
	recordForms,
	stubFetch,
} from "#/test/fetch";
import { signedIn } from "#/test/org-chart";
import fr from "../../../messages/fr.json";
import { errorsAtOnce } from "./ErrorTable";
import { type ImportFile, importFiles, maxFileBytes } from "./files";
import type { ImportError, InvitationsReport, OrgChartReport } from "./report";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

// The first render compiles the page's files, which can take longer than findBy's default second.
const slow = { timeout: 5000 };

const labels: Record<ImportFile, string> = {
	units: fr.import_units,
	positions: fr.import_positions,
	people: fr.import_people,
};

const counts = (created: number, updated = 0, unchanged = 0) => ({
	sha256: "",
	created,
	updated,
	unchanged,
});
const peopleCounts = (created: number, toInvite: number, unchanged = 0) => ({
	sha256: "",
	created,
	unchanged,
	toInvite,
});
const unknownUnit: ImportError = {
	file: "positions",
	line: 23,
	column: "unit_code",
	code: "organization.import.unknown_unit",
};

type Answer<T> = (
	dryRun: boolean,
	request: number,
) => Partial<T> | Response | Promise<Response>;

/** The API. Each import gets its dry run or not, and how many of the same came before it. */
function serve({
	chart = (dryRun) => ({ saved: !dryRun }),
	invitations = () => ({}),
	held = [permissions.organizationImport, permissions.usersManage],
}: {
	chart?: Answer<OrgChartReport>;
	invitations?: Answer<InvitationsReport>;
	held?: Permission[];
} = {}) {
	const forms = recordForms();
	const calls: string[] = [];
	const seen = new Map<string, number>();
	const answer = async <T,>(name: string, respond: Answer<T>, rest: T) => {
		const { dryRun } = await formParts(forms[calls.length]);
		const call = dryRun === "true" ? `check ${name}` : name;
		calls.push(call);
		const before = seen.get(call) ?? 0;
		seen.set(call, before + 1);
		const body = await respond(dryRun === "true", before);
		return body instanceof Response ? body : json(200, { ...rest, ...body });
	};
	stubFetch(({ path }) => {
		if (path === "/bff/user") return json(200, signedIn(held));
		if (path === "/api/v1/organization/units") {
			return json(200, { items: [], canManageTopLevel: false });
		}
		if (path === "/api/v1/organization/import") {
			return answer("chart", chart, {
				saved: false,
				units: null,
				positions: null,
				people: null,
				errors: [],
			});
		}
		if (path === "/api/v1/users/invitations/import") {
			return answer("invitations", invitations, {
				toInvite: 0,
				alreadyUsers: 0,
				invited: 0,
				errors: [],
			});
		}
		throw new Error(`Unexpected request: ${path}`);
	});
	return { calls, forms };
}

async function open() {
	const app = renderApp("/organization/import");
	await screen.findByRole("heading", { name: fr.import_stepFiles }, slow);
	return app;
}

const chooseButton = (kind: ImportFile) =>
	screen.getByRole("button", { name: `${fr.import_choose} ${labels[kind]}` });

function choose(kind: ImportFile, file = new File(["code"], `${kind}.csv`)) {
	const input =
		document.querySelectorAll<HTMLInputElement>('input[type="file"]')[
			importFiles.indexOf(kind)
		];
	fireEvent.change(input, { target: { files: [file] } });
}

const click = (name: string) => {
	const button = screen.getByRole("button", { name });
	// As a click does in a browser.
	act(() => button.focus());
	fireEvent.click(button);
};
const title = (name: string) =>
	screen.findByRole("heading", { level: 2, name }, slow);
/** Waits for a step, whose title then has the focus. */
const arrived = async (name: string) => {
	const heading = await title(name);
	expect(document.activeElement).toBe(heading);
};
/** A message's text, as the queries read it: with plain spaces. */
const plain = (message: string) => message.replaceAll("\u00a0", " ");
const seeText = (message: string) => screen.getByText(plain(message));
const errorCount = (count: number) =>
	fr.import_errors.replace("{count}", String(count));

/** The numbers of a file's card, by label. */
const cardOf = (kind: ImportFile) =>
	Object.fromEntries(
		within(
			screen.getByRole("heading", { level: 3, name: labels[kind] })
				.parentElement as HTMLElement,
		)
			.getAllByRole("term")
			.map((term) => [term.textContent, term.nextElementSibling?.textContent]),
	);

/** The table's lines, without its header. */
const errorLines = () =>
	screen
		.getAllByRole("row")
		.slice(1)
		.map((row) =>
			within(row)
				.getAllByRole("cell")
				.map((cell) => cell.textContent),
		);

/** Goes to the report of `kinds`. */
async function check(...kinds: ImportFile[]) {
	for (const kind of kinds) choose(kind);
	click(fr.import_check);
	await waitFor(
		() =>
			expect(
				screen.queryByRole("button", { name: fr.import_back }),
			).not.toBeNull(),
		slow,
	);
}

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	window.history.replaceState(null, "", "/");
});

describe("the files", () => {
	it("each have a template to download and their columns, under their own name", async () => {
		serve();
		await open();

		for (const kind of importFiles) {
			const link = screen.getByRole("link", {
				name: `${fr.import_template} ${labels[kind]}`,
			});
			expect(link.getAttribute("download")).toBe(`${kind}.csv`);
			expect(link.getAttribute("href")).toMatch(/^data:text\/csv/);
			chooseButton(kind);
		}
		screen.getByText("reports_to_code");
		seeText(fr.import_col_startDate);
		// Opening the page leaves the focus where it was.
		expect(document.activeElement).toBe(document.body);
	});

	it("open the browser's file chooser from a button in the user's language", async () => {
		serve();
		await open();
		const opened = vi
			.spyOn(HTMLInputElement.prototype, "click")
			.mockImplementation(() => undefined);

		fireEvent.click(chooseButton("positions"));

		expect(opened.mock.instances).toEqual([
			document.querySelectorAll('input[type="file"]')[1],
		]);
		opened.mockRestore();
	});

	it("are at least one", async () => {
		const { calls } = serve();
		await open();

		click(fr.import_check);

		expect(screen.getByRole("alert").textContent).toBe(
			fr.err_organization_import_file_required,
		);
		expect(calls).toEqual([]);

		choose("units");
		expect(screen.queryByRole("alert")).toBeNull();
	});

	it("can be taken back", async () => {
		serve();
		await open();
		choose("units");
		screen.getByText("units.csv");

		click(`${fr.import_remove} ${fr.import_units}`);

		expect(screen.queryByText("units.csv")).toBeNull();
		expect(document.activeElement).toBe(chooseButton("units"));
	});

	it("are refused over 2 MiB, before anything is sent", async () => {
		const { calls } = serve();
		await open();
		const large = (bytes: number) =>
			new File([new Uint8Array(bytes)], "positions.csv");

		choose("units");
		choose("positions", large(maxFileBytes + 1));
		screen.getByText(fr.err_organization_import_file_too_large);
		click(fr.import_check);

		expect(document.activeElement).toBe(chooseButton("positions"));
		expect(calls).toEqual([]);

		choose("positions", large(maxFileBytes));
		expect(
			screen.queryByText(fr.err_organization_import_file_too_large),
		).toBeNull();
		click(fr.import_check);
		await title(fr.import_ready);
	});

	it("are chosen again when they can't be read any more", async () => {
		const { calls } = serve();
		await open();
		const changed = new File(["code"], "units.csv");
		changed.arrayBuffer = () => Promise.reject(new DOMException("changed"));

		choose("units", changed);
		click(fr.import_check);

		await screen.findByText(fr.import_unreadable);
		expect(document.activeElement).toBe(chooseButton("units"));
		expect(calls).toEqual([]);
	});

	it("show what the API says about them, and any other refusal by the button", async () => {
		serve({
			chart: (_, request) =>
				request === 0
					? problem(400, "validation.failed", {
							errors: { people: ["organization.import.file_too_large"] },
						})
					: problem(500, "http.internal_server_error"),
		});
		await open();
		choose("people");

		click(fr.import_check);
		await screen.findByText(fr.err_organization_import_file_too_large);
		expect(document.activeElement).toBe(chooseButton("people"));
		expect(screen.queryByRole("alert")).toBeNull();

		choose("people");
		click(fr.import_check);
		expect((await screen.findByRole("alert")).textContent).toBe(
			fr.err_http_internal_server_error,
		);
	});

	it("say that they are being checked, and drop a check about other files", async () => {
		let answer = (_: Response) => {};
		const { calls } = serve({
			chart: () =>
				new Promise<Response>((resolve) => {
					answer = resolve;
				}),
		});
		await open();
		choose("units");

		click(fr.import_check);
		const button = await screen.findByRole("button", {
			name: fr.import_checking,
		});
		expect(document.activeElement).toBe(button);
		expect(screen.getByRole("status").textContent).toBe(fr.import_checking);
		await waitFor(() => expect(calls).toHaveLength(1));
		// A second click sends nothing more.
		fireEvent.click(button);

		choose("positions");
		await screen.findByRole("button", { name: fr.import_check });
		await act(async () => {
			answer(json(200, { units: counts(1), errors: [], people: null }));
			await later(json(200, {}));
		});

		await title(fr.import_stepFiles);
		expect(calls).toHaveLength(1);
	});
});

describe("the report", () => {
	it("lists each error with its file, line and column, and nothing can be imported", async () => {
		const { calls } = serve({
			chart: () => ({
				units: counts(12),
				positions: counts(29),
				errors: [unknownUnit],
			}),
		});
		await open();

		await check("units", "positions");

		await arrived(errorCount(1));
		expect(errorLines()).toEqual([
			[
				fr.import_positions,
				"23",
				"unit_code",
				fr.err_organization_import_unknown_unit,
			],
		]);
		expect(cardOf("units")).toEqual({
			[fr.import_created]: "12",
			[fr.import_updated]: "0",
			[fr.import_unchanged]: "0",
		});
		expect(
			screen.queryByRole("button", { name: fr.import_confirm }),
		).toBeNull();
		expect(calls).toEqual(["check chart"]);

		// The files are still there, to change one.
		click(fr.import_back);
		await arrived(fr.import_stepFiles);
		screen.getByText("units.csv");
		screen.getByText("positions.csv");
	});

	it("shows no counts when a file couldn't be read: its lines weren't checked", async () => {
		serve({
			chart: () => ({
				units: counts(0),
				errors: [
					{ file: "units", line: null, column: null, code: "csv.not_utf8" },
				],
			}),
		});
		await open();

		await check("units");

		await title(errorCount(1));
		seeText(fr.import_unread);
		expect(screen.queryByRole("term")).toBeNull();
		expect(errorLines()).toEqual([
			[fr.import_units, "—", "—", fr.err_csv_not_utf8],
		]);
	});

	it("shows the first errors of many, and the next ones on demand", async () => {
		const total = errorsAtOnce * 2 + 1;
		serve({
			chart: () => ({
				units: counts(0),
				errors: Array.from({ length: total }, (_, index) => ({
					file: "units" as const,
					line: index + 2,
					column: "name",
					code: "validation.required",
				})),
			}),
		});
		await open();
		await check("units");
		await title(errorCount(total));

		const more = (left: number) =>
			fr.import_moreErrors.replace("{count}", String(left));
		const lines = () => screen.getAllByRole("row").slice(1);
		expect(lines()).toHaveLength(errorsAtOnce);

		click(more(errorsAtOnce + 1));
		expect(lines()).toHaveLength(errorsAtOnce * 2);
		expect(document.activeElement).toBe(lines()[errorsAtOnce]);

		click(more(1));
		expect(lines()).toHaveLength(total);
		expect(document.activeElement).toBe(lines()[errorsAtOnce * 2]);
		expect(screen.queryByRole("button", { name: more(0) })).toBeNull();
	});

	it("says when the files change nothing", async () => {
		serve({ chart: (dryRun) => ({ saved: !dryRun, units: counts(0, 0, 12) }) });
		await open();

		await check("units");

		await title(fr.import_ready);
		seeText(fr.import_noChange);
		screen.getByRole("button", { name: fr.import_confirm });
	});

	it("doesn't let someone who can't invite import people without an account", async () => {
		const { calls } = serve({
			held: [permissions.organizationImport],
			chart: () => ({ people: peopleCounts(6, 2) }),
		});
		await open();

		await check("people");

		await title(fr.import_ready);
		seeText(fr.import_cannotInvite.replace("{count}", "2"));
		expect(
			screen.queryByRole("button", { name: fr.import_confirm }),
		).toBeNull();
		expect(calls).toEqual(["check chart"]);
	});

	it("lets someone who can't invite import people who all have an account", async () => {
		const { calls } = serve({
			held: [permissions.organizationImport],
			chart: (dryRun) => ({ saved: !dryRun, people: peopleCounts(6, 0) }),
		});
		await open();
		await check("people");

		click(fr.import_confirm);

		await title(fr.import_done);
		expect(calls).toEqual(["check chart", "chart"]);
	});
});

describe("the import", () => {
	it("saves the units and the positions, and leads to the org chart", async () => {
		const { calls } = serve({
			chart: (dryRun) => ({
				saved: !dryRun,
				units: counts(12),
				positions: counts(30, 1, 2),
			}),
		});
		await open();
		await check("units", "positions");
		await title(fr.import_ready);
		screen.getByText(fr.import_readyText);

		click(fr.import_confirm);

		await arrived(fr.import_done);
		expect(cardOf("positions")).toEqual({
			[fr.import_created]: "30",
			[fr.import_updated]: "1",
			[fr.import_unchanged]: "2",
		});
		expect(calls).toEqual(["check chart", "chart"]);

		fireEvent.click(screen.getByRole("link", { name: fr.import_seeChart }));
		await waitFor(() => expect(currentUrl()).toBe("/organization"));
	});

	it("says how many invitations go out, sends them first, and shows how far it is", async () => {
		let finish = (_: Response) => {};
		let inviteTheRest = () => {};
		const { calls } = serve({
			chart: (dryRun) =>
				dryRun
					? // Someone in two positions gets one invitation.
						{ people: peopleCounts(131, 130) }
					: new Promise<Response>((resolve) => {
							finish = resolve;
						}),
			invitations: (dryRun, request) =>
				dryRun
					? { toInvite: 130 }
					: request === 0
						? later(json(200, { toInvite: 30, invited: 100, errors: [] }))
						: new Promise<Response>((resolve) => {
								inviteTheRest = () =>
									resolve(json(200, { toInvite: 0, invited: 30, errors: [] }));
							}),
		});
		await open();
		await check("people");
		await title(fr.import_ready);
		seeText(fr.import_willInvite.replace("{count}", "130"));

		click(fr.import_confirm);

		await arrived(fr.import_running);
		const invited = (done: number) =>
			plain(fr.import_invited)
				.replace("{done}", String(done))
				.replace("{total}", "130");
		const bar = screen.getByRole<HTMLProgressElement>("progressbar");
		expect(bar.value).toBe(0);
		screen.getByText(invited(0));
		await screen.findByText(invited(100));
		expect(bar.value).toBe(100);
		await waitFor(() =>
			expect(calls.filter((call) => call === "invitations")).toHaveLength(2),
		);
		inviteTheRest();
		await screen.findByText(fr.import_saving);
		expect(bar.value).toBe(130);

		await waitFor(() => expect(calls.at(-1)).toBe("chart"));
		finish(
			json(200, {
				saved: true,
				units: null,
				positions: null,
				people: peopleCounts(131, 0),
				errors: [],
			}),
		);
		await title(fr.import_done);
		expect(cardOf("people")).toEqual({
			[fr.import_invitations]: "130",
			[fr.import_assignments]: "131",
			[fr.import_unchanged]: "0",
		});
		expect(calls).toEqual([
			"check chart",
			"check invitations",
			"invitations",
			"invitations",
			"chart",
		]);

		// Another import starts without this one's files.
		click(fr.import_again);
		await title(fr.import_stepFiles);
		expect(screen.queryByText("people.csv")).toBeNull();
	});

	it("stops when someone can't be invited, and says who and how many were", async () => {
		const { calls } = serve({
			chart: () => ({ people: peopleCounts(6, 6) }),
			invitations: (dryRun, request) =>
				dryRun
					? { toInvite: [6, 1][request] }
					: {
							toInvite: 1,
							invited: [5, 0][request],
							errors: [
								{ line: 4, column: null, code: "identity.provider.refused" },
							],
						},
		});
		await open();
		await check("people");

		click(fr.import_confirm);

		await arrived(fr.import_stopped);
		seeText(fr.import_invited.replace("{done}", "5").replace("{total}", "6"));
		expect(errorLines()).toEqual([
			[fr.import_people, "4", "—", fr.err_identity_provider_refused],
		]);
		expect(calls).not.toContain("chart");

		// A new check says what is left.
		click(fr.import_recheck);
		await title(fr.import_ready);
		seeText(fr.import_willInvite.replace("{count}", "1"));
	});

	it("says why it stopped when the server doesn't answer, and a new check says what was saved", async () => {
		serve({
			chart: (dryRun, request) => {
				if (!dryRun) return problem(502, "http.error");
				return [
					{ units: counts(12) },
					problem(500, "http.internal_server_error"),
					{ units: counts(0, 0, 12) },
				][request];
			},
		});
		await open();
		await check("units");

		click(fr.import_confirm);
		await title(fr.import_stopped);
		screen.getByText(fr.err_unknown);
		screen.getByText(fr.import_stoppedText);
		expect(screen.queryByRole("table")).toBeNull();

		click(fr.import_recheck);
		expect((await screen.findByRole("alert")).textContent).toBe(
			fr.err_http_internal_server_error,
		);

		click(fr.import_recheck);
		await title(fr.import_ready);
		seeText(fr.import_noChange);
	});
});

describe("a new check", () => {
	it("is dropped when the user goes back to the files", async () => {
		let answer = () => {};
		const { calls } = serve({
			chart: (dryRun, request) => {
				if (!dryRun) return problem(502, "http.error");
				if (request === 0) return { units: counts(12) };
				return new Promise<Response>((resolve) => {
					answer = () =>
						resolve(
							json(200, {
								units: counts(12),
								positions: null,
								people: null,
								errors: [],
							}),
						);
				});
			},
		});
		await open();
		await check("units");
		click(fr.import_confirm);
		await title(fr.import_stopped);

		click(fr.import_recheck);
		await waitFor(() => expect(calls).toHaveLength(3));
		click(fr.import_back);
		await title(fr.import_stepFiles);
		await act(async () => {
			answer();
			await later(json(200, {}));
		});

		screen.getByRole("heading", { level: 2, name: fr.import_stepFiles });
	});
});

describe("leaving during the import", () => {
	/** An import that waits for `finish`. */
	async function importing() {
		let finish = () => {};
		const served = serve({
			chart: (dryRun) =>
				dryRun
					? { units: counts(12) }
					: new Promise<Response>((resolve) => {
							finish = () =>
								resolve(
									json(200, {
										saved: true,
										units: counts(12),
										positions: null,
										people: null,
										errors: [],
									}),
								);
						}),
		});
		await open();
		await check("units");
		click(fr.import_confirm);
		await title(fr.import_running);
		await waitFor(() => expect(served.calls).toContain("chart"));
		return { ...served, finish: () => finish() };
	}

	const elsewhere = () =>
		screen.getAllByRole("link", { name: fr.nav_dashboard })[0];

	itFollowsTheKeyboard(async () => {
		await importing();
		return elsewhere();
	});

	it("asks first, and goes on when the user stays", async () => {
		const { finish } = await importing();

		fireEvent.click(elsewhere());
		const dialog = await screen.findByRole("dialog", {
			name: fr.import_leaveTitle,
		});
		fireEvent.click(within(dialog).getByRole("button", { name: fr.c_cancel }));

		await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
		expect(currentUrl()).toBe("/organization/import");
		finish();
		await title(fr.import_done);
	});

	it("leaves when the user says so", async () => {
		await importing();

		fireEvent.click(elsewhere());
		await screen.findByRole("dialog");
		fireEvent.click(screen.getByRole("button", { name: fr.import_leave }));

		await waitFor(() => expect(currentUrl()).toBe("/dashboard"));
	});

	it("sends nothing more once the user has left", async () => {
		let answer = () => {};
		const { calls } = serve({
			chart: () => ({ people: peopleCounts(150, 150) }),
			invitations: (dryRun) =>
				dryRun
					? { toInvite: 150 }
					: new Promise<Response>((resolve) => {
							answer = () =>
								resolve(json(200, { toInvite: 50, invited: 100, errors: [] }));
						}),
		});
		await open();
		await check("people");
		click(fr.import_confirm);
		await waitFor(() => expect(calls.at(-1)).toBe("invitations"));

		fireEvent.click(elsewhere());
		await screen.findByRole("dialog");
		fireEvent.click(screen.getByRole("button", { name: fr.import_leave }));
		await waitFor(() => expect(currentUrl()).toBe("/dashboard"));
		await act(async () => {
			answer();
			await later(json(200, {}));
		});

		expect(calls.filter((call) => call === "invitations")).toHaveLength(1);
		expect(calls).not.toContain("chart");
	});

	it("doesn't ask during the next import about the one before", async () => {
		const { finish, calls } = await importing();
		fireEvent.click(elsewhere());
		await screen.findByRole("dialog");
		finish();
		await title(fr.import_done);

		click(fr.import_again);
		await title(fr.import_stepFiles);
		await check("units");
		click(fr.import_confirm);
		await title(fr.import_running);

		expect(screen.queryByRole("dialog")).toBeNull();
		await waitFor(() =>
			expect(calls.filter((call) => call === "chart")).toHaveLength(2),
		);
		finish();
		await title(fr.import_done);
	});

	it("shows the result when the import ends while it asks", async () => {
		const { finish } = await importing();
		fireEvent.click(elsewhere());
		await screen.findByRole("dialog");

		finish();

		await title(fr.import_done);
		await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
		expect(currentUrl()).toBe("/organization/import");
		// Nothing is under way any more.
		fireEvent.click(elsewhere());
		await waitFor(() => expect(currentUrl()).toBe("/dashboard"));
	});

	it("makes the browser ask too, before it closes the tab, and only then", async () => {
		const closing = () => {
			const event = new Event("beforeunload", { cancelable: true });
			window.dispatchEvent(event);
			return event.defaultPrevented;
		};
		const { finish } = await importing();
		expect(closing()).toBe(true);

		finish();
		await title(fr.import_done);
		await waitFor(() => expect(closing()).toBe(false));
	});
});
