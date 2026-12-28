import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "#/api/errors";
import {
	formParts,
	json,
	problem,
	recordForms,
	type SentRequest,
	stubFetch,
} from "#/test/fetch";
import { checkFiles, importCheckedFiles } from "./queries";
import { mergeReports } from "./report";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

const chartPath = "/api/v1/organization/import";

const people = { sha256: "", created: 250, unchanged: 0, toInvite: 250 };
const chart = {
	saved: false,
	units: null,
	positions: null,
	people,
	errors: [],
};
const invited = (toInvite: number, count: number, errors: unknown[] = []) =>
	json(200, { toInvite, alreadyUsers: 0, invited: count, errors });

const files = {
	units: new File(["code;name"], "units.csv"),
	people: new File(["email"], "people.csv"),
};

/** Imports a file of 250 people. Each request for invitations gets the next of `answers`; the org chart is saved, or answers `saved`. */
function importPeople(
	answers: (Response | Error)[],
	saved: () => Response = () => json(200, { ...chart, saved: true }),
) {
	const forms = recordForms();
	const sent = stubFetch(({ path }) => {
		if (path === chartPath) return saved();
		const answer = answers.shift();
		if (answer === undefined) throw new Error("One request too many.");
		if (answer instanceof Error) throw answer;
		return answer;
	});
	const onInvited = vi.fn();
	const controller = new AbortController();
	const outcome = importCheckedFiles(
		{ files, report: mergeReports(chart) },
		{ onInvited, signal: controller.signal },
	);
	// Its rejection is read later.
	outcome.catch(() => undefined);
	return { sent, forms, onInvited, controller, outcome };
}

const paths = (sent: SentRequest[]) =>
	sent.map(({ path }) => (path === chartPath ? "chart" : "invitations"));
const lostAnswer = () => new TypeError("Failed to fetch");
const timeout = () => new Response("<html>", { status: 504 });

afterEach(() => vi.unstubAllGlobals());

describe("checking the files", () => {
	it("asks for both dry runs, with the files, and the user's time zone for the dates", async () => {
		const forms = recordForms();
		const sent = stubFetch(({ path }) =>
			path === chartPath ? json(200, chart) : invited(3, 0),
		);

		const { report } = await checkFiles(files, true);

		expect(report.toInvite).toBe(3);
		expect(paths(sent).sort()).toEqual(["chart", "invitations"]);
		for (const [index, { path, method, request }] of sent.entries()) {
			expect(method).toBe("POST");
			expect(request.headers.get("X-CSRF")).toBe("1");
			expect(request.headers.get("Content-Type")).toMatch(
				/^multipart\/form-data; boundary=/,
			);
			expect(await formParts(forms[index])).toEqual(
				path === chartPath
					? {
							units: "units.csv: code;name",
							people: "people.csv: email",
							timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
							dryRun: "true",
						}
					: { people: "people.csv: email", dryRun: "true" },
			);
		}
	});

	it("doesn't ask for the invitations without a people file, nor for a user who can't invite", async () => {
		const forms = recordForms();
		const sent = stubFetch(() => json(200, { ...chart, people: null }));

		await checkFiles({ units: files.units }, true);
		expect(await formParts(forms[0])).toEqual({
			units: "units.csv: code;name",
			dryRun: "true",
		});
		await checkFiles(files, false);

		expect(paths(sent)).toEqual(["chart", "chart"]);
	});
});

describe("importing checked files", () => {
	beforeEach(() => {
		vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout"] });
	});
	afterEach(() => vi.useRealTimers());

	it("invites a group at a time, then imports the org chart", async () => {
		const { sent, forms, onInvited, outcome } = importPeople([
			invited(150, 100),
			invited(50, 100),
			invited(0, 50),
		]);

		await expect(outcome).resolves.toMatchObject({ saved: true });

		expect(paths(sent)).toEqual([
			"invitations",
			"invitations",
			"invitations",
			"chart",
		]);
		expect(onInvited.mock.calls).toEqual([[150], [50], [0]]);
		expect(await formParts(forms[0])).toEqual({
			people: "people.csv: email",
			dryRun: "false",
		});
		expect(await formParts(forms[3])).toMatchObject({
			units: "units.csv: code;name",
			people: "people.csv: email",
			dryRun: "false",
		});
	});

	it("leaves the org chart alone when someone couldn't be invited, and says who", async () => {
		const refused = {
			line: 7,
			column: null,
			code: "identity.provider.refused",
		};
		const { sent, outcome } = importPeople([
			// The first group went out all the same: the others may go too.
			invited(151, 99, [refused]),
			invited(1, 150, [refused]),
			invited(1, 0, [refused]),
		]);

		await expect(outcome).resolves.toEqual({
			saved: false,
			errors: [{ file: "people", ...refused }],
		});
		expect(paths(sent)).toEqual(["invitations", "invitations", "invitations"]);
	});

	it("sends a group again when its answer is lost, a little later", async () => {
		const { sent, outcome } = importPeople([
			lostAnswer(),
			timeout(),
			invited(100, 100),
			// An answer in between: the next lost ones count from the start.
			timeout(),
			lostAnswer(),
			invited(0, 0),
		]);

		await vi.advanceTimersByTimeAsync(999);
		expect(sent).toHaveLength(1);
		await vi.advanceTimersByTimeAsync(1);
		expect(sent).toHaveLength(2);
		await vi.advanceTimersByTimeAsync(10_000);

		await expect(outcome).resolves.toMatchObject({ saved: true });
		expect(sent).toHaveLength(7);
	});

	it("gives up when three answers in a row are lost", async () => {
		const { sent, outcome } = importPeople([timeout(), timeout(), timeout()]);

		await vi.advanceTimersByTimeAsync(60_000);

		await expect(outcome).rejects.toMatchObject({ status: 504 });
		expect(sent).toHaveLength(3);
	});

	it("doesn't insist when the API refuses", async () => {
		const { sent, outcome } = importPeople([
			problem(403, "authorization.permission_missing"),
		]);

		await expect(outcome).rejects.toBeInstanceOf(ApiError);
		expect(sent).toHaveLength(1);
	});

	it("doesn't send the org chart again: it may have been saved", async () => {
		const { sent, outcome } = importPeople([invited(0, 250)], () => {
			throw lostAnswer();
		});

		await vi.advanceTimersByTimeAsync(60_000);

		await expect(outcome).rejects.toMatchObject({
			code: "network.unreachable",
		});
		expect(paths(sent)).toEqual(["invitations", "chart"]);
	});

	it("says what the org chart refuses, when it changed since the check", async () => {
		const error = {
			file: "people",
			line: 2,
			column: "position_code",
			code: "organization.import.unknown_position",
		};
		const { outcome } = importPeople([invited(0, 250)], () =>
			json(200, { ...chart, errors: [error] }),
		);

		await expect(outcome).resolves.toEqual({ saved: false, errors: [error] });
	});

	it("stops before the next request once its page is gone", async () => {
		const { sent, controller, outcome } = importPeople([
			timeout(),
			invited(0, 250),
		]);

		await vi.advanceTimersByTimeAsync(500);
		controller.abort();
		await vi.advanceTimersByTimeAsync(60_000);

		await expect(outcome).rejects.toMatchObject({ name: "AbortError" });
		expect(sent).toHaveLength(1);
	});

	it("stops there too when the last answer comes all the same", async () => {
		const answered = importPeople([invited(150, 100), invited(0, 150)]);
		answered.onInvited.mockImplementationOnce(() =>
			answered.controller.abort(),
		);

		await expect(answered.outcome).rejects.toMatchObject({
			name: "AbortError",
		});
		expect(answered.sent).toHaveLength(1);
	});

	it("invites nobody when every person is a user already", async () => {
		const sent = stubFetch(() => json(200, { ...chart, saved: true }));

		await importCheckedFiles(
			{
				files,
				report: mergeReports({ ...chart, people: { ...people, toInvite: 0 } }),
			},
			{ onInvited: vi.fn(), signal: new AbortController().signal },
		);

		expect(paths(sent)).toEqual(["chart"]);
	});
});
