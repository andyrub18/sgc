import { useMutation, useQueryClient } from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import { loadErrorMessages } from "#/api/load-error-messages";
import { shouldRetry } from "#/api/query-client";
import { organizationKeys } from "#/features/organization/queries";
import { sessionKeys } from "#/features/session/queries";
import { userKeys } from "#/features/users/queries";
import { type ChosenFiles, readFiles } from "./files";
import {
	type ImportError,
	mergeReports,
	type OrgChartReport,
	peopleErrors,
	type Report,
} from "./report";

// The API's document writes a file as a string. `toForm` sends it as the file it is.
const part = (file: File | undefined) => file as unknown as string | undefined;

/** A request's body as a multipart form, without the parts that aren't there. The browser writes its `Content-Type`. */
function toForm(parts: object): FormData {
	const form = new FormData();
	for (const [name, value] of Object.entries(parts)) {
		if (value instanceof File) form.append(name, value);
		else if (value !== undefined) form.append(name, String(value));
	}
	return form;
}

/** The org chart's import (`POST /api/v1/organization/import`): the units, the positions, and who holds them. */
const sendChart = (
	{ units, positions, people }: ChosenFiles,
	dryRun: boolean,
	signal?: AbortSignal,
) =>
	unwrap(
		api.POST("/api/v1/organization/import", {
			body: {
				units: part(units),
				positions: part(positions),
				people: part(people),
				// A start date begins at midnight where the user is.
				timeZone: people && Intl.DateTimeFormat().resolvedOptions().timeZone,
				dryRun,
			},
			bodySerializer: toForm,
			signal,
		}),
	);

/** The invitations of a people file (`POST /api/v1/users/invitations/import`), at most 100 at a time. */
const sendInvitations = (people: File, dryRun: boolean, signal?: AbortSignal) =>
	unwrap(
		api.POST("/api/v1/users/invitations/import", {
			body: { people: part(people), dryRun },
			bodySerializer: toForm,
			signal,
		}),
	);

export type CheckedFiles = {
	/** What the check read, and what the import will send. */
	files: ChosenFiles;
	report: Report;
};

/** What an import of these files would do. `canInvite`: whether the user may invite the people who have no account. */
export async function checkFiles(
	chosen: ChosenFiles,
	canInvite: boolean,
): Promise<CheckedFiles> {
	const files = await readFiles(chosen);
	const [chart, invitations] = await Promise.all([
		sendChart(files, true),
		files.people && canInvite ? sendInvitations(files.people, true) : undefined,
		// The report's codes come in an answer that succeeded, so `unwrap` doesn't load their messages.
		loadErrorMessages(),
	]);
	return { files, report: mergeReports(chart, invitations) };
}

/** What an import saved, or the errors that stopped it: people who couldn't be invited, or files that don't fit the org chart any more. */
export type ImportOutcome =
	| { saved: true; chart: OrgChartReport }
	| { saved: false; errors: readonly ImportError[] };

export type ImportOptions = {
	/** Called after each group of invitations, with the number of people left to invite. */
	onInvited: (left: number) => void;
	/** Stops before the next request. */
	signal: AbortSignal;
};

/**
 * Imports checked files: the invitations first, a group at a time, then the org chart, whose people must be users by then (B8).
 * A person who is a user already gets no second invitation, so a group whose answer was lost, to a proxy's timeout say, is sent again.
 * The org chart isn't: a new check says whether it was saved.
 */
export async function importCheckedFiles(
	{ files, report }: CheckedFiles,
	{ onInvited, signal }: ImportOptions,
): Promise<ImportOutcome> {
	if (files.people && report.toInvite > 0) {
		const errors = await inviteAll(files.people, { onInvited, signal });
		if (errors) return { saved: false, errors };
	}
	signal.throwIfAborted();
	const chart = await sendChart(files, false, signal);
	return chart.saved
		? { saved: true, chart }
		: { saved: false, errors: chart.errors };
}

// Invites everyone, or returns the errors of those it couldn't.
async function inviteAll(
	people: File,
	{ onInvited, signal }: ImportOptions,
): Promise<ImportError[] | undefined> {
	let lost = 0;
	while (true) {
		signal.throwIfAborted();
		try {
			const answer = await sendInvitations(people, false, signal);
			lost = 0;
			onInvited(answer.toInvite);
			if (answer.toInvite === 0) return undefined;
			// Only people it can't invite are left, or the identity provider is down.
			if (answer.invited === 0) return peopleErrors(answer.errors);
		} catch (error) {
			if (!shouldRetry(lost, error)) throw error;
			await wait(1000 * 2 ** lost, signal);
			lost++;
		}
	}
}

const wait = (ms: number, signal: AbortSignal) =>
	new Promise<void>((resolve, reject) => {
		const timer = setTimeout(resolve, ms);
		signal.addEventListener("abort", () => {
			clearTimeout(timer);
			reject(signal.reason);
		});
	});

export const useCheckFiles = (canInvite: boolean) =>
	useMutation({
		mutationFn: (chosen: ChosenFiles) => checkFiles(chosen, canInvite),
	});

/** Imports checked files. Whatever happens, what it may have changed loads again: invitations stay when the import stops. */
export function useImportFiles() {
	const queryClient = useQueryClient();
	return useMutation({
		mutationFn: ({
			checked,
			...options
		}: { checked: CheckedFiles } & ImportOptions) =>
			importCheckedFiles(checked, options),
		onSettled: () => {
			// The user may have given themselves a position, with its roles.
			for (const queryKey of [
				organizationKeys.all,
				userKeys.all,
				sessionKeys.user(),
			]) {
				void queryClient.invalidateQueries({ queryKey });
			}
		},
	});
}
