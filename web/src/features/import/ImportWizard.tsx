import { Link, useBlocker } from "@tanstack/react-router";
import { lazy, Suspense, useEffect, useRef, useState } from "react";
import { flushSync } from "react-dom";
import { errorMessage, messageForCode } from "#/api/error-messages";
import { ApiError } from "#/api/errors";
import Button from "#/components/Button";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import { Counts } from "./Counts";
import { ErrorTable } from "./ErrorTable";
import { CheckButton, FilesStep, focusFile } from "./FilesStep";
import {
	type ChosenFiles,
	type ImportFile,
	importFiles,
	maxFileBytes,
	UnreadableFileError,
} from "./files";
import { type CheckedFiles, useCheckFiles, useImportFiles } from "./queries";
import { ReportStep } from "./ReportStep";
import type { ImportError, OrgChartReport } from "./report";
import { StepTitle } from "./StepTitle";

// Loads just after the page, and not when the user leaves: a file that a deployment has removed reloads the page (`reload-on-stale-chunk.ts`),
// which would stop an import under way.
const loadConfirmDialog = () => import("#/components/ConfirmDialog");
const ConfirmDialog = lazy(loadConfirmDialog);

type FileErrors = Partial<Record<ImportFile, string>>;

type View =
	| { step: "files" }
	| { step: "report"; checked: CheckedFiles }
	/** `left`: how many people there still are to invite. */
	| { step: "running"; checked: CheckedFiles; left: number }
	| {
			step: "stopped";
			checked: CheckedFiles;
			left: number;
			/** What failed: a request, or some lines. */
			error?: Error;
			errors: readonly ImportError[];
	  }
	| { step: "done"; checked: CheckedFiles; chart: OrgChartReport };

// The three steps, by what shows.
const stepOf: Record<View["step"], number> = {
	files: 0,
	report: 1,
	running: 2,
	stopped: 2,
	done: 2,
};

/**
 * The import of the org chart: the files, then what they would do, then the import itself, which first invites the people who have no account.
 * The files stay in the page: leaving it loses them.
 */
export function ImportWizard() {
	const canInvite = can(useSignedInUser(), permissions.usersManage);
	const [chosen, setChosen] = useState<ChosenFiles>({});
	const [fileErrors, setFileErrors] = useState<FileErrors>({});
	const [checkError, setCheckError] = useState<string>();
	const [view, setView] = useState<View>({ step: "files" });
	// Whether the user has been through another step: the first one then takes the focus when it comes back.
	const [moved, setMoved] = useState(false);
	const check = useCheckFiles(canInvite);
	const importChecked = useImportFiles();
	const running = view.step === "running";

	// Leaving the page stops the import before its next request.
	const controller = useRef<AbortController>(null);
	useEffect(() => () => controller.current?.abort(), []);
	const newRun = () => {
		const run = new AbortController();
		controller.current = run;
		return run;
	};

	function show(next: View) {
		setMoved(true);
		setView(next);
	}

	function choose(kind: ImportFile, file: File | undefined) {
		// A check under way is about the other files.
		check.reset();
		setCheckError(undefined);
		setChosen({ ...chosen, [kind]: file });
		setFileErrors({
			...fileErrors,
			[kind]:
				file && file.size > maxFileBytes
					? messageForCode("organization.import.file_too_large")
					: undefined,
		});
	}

	function refuse(errors: FileErrors) {
		flushSync(() => setFileErrors(errors));
		const first = importFiles.find((kind) => errors[kind] !== undefined);
		if (first) focusFile(first);
	}

	function checkFiles(files: ChosenFiles) {
		setCheckError(undefined);
		if (importFiles.every((kind) => files[kind] === undefined)) {
			setCheckError(messageForCode("organization.import.file_required"));
			return;
		}
		if (importFiles.some((kind) => fileErrors[kind] !== undefined)) {
			refuse(fileErrors);
			return;
		}
		check.mutate(files, {
			onSuccess: (checked) => show({ step: "report", checked }),
			onError: (error) => {
				const refused = refusedFiles(error);
				if (refused) refuse(refused);
				else setCheckError(errorMessage(error));
			},
		});
	}

	function start(checked: CheckedFiles) {
		const { signal } = newRun();
		show({ step: "running", checked, left: checked.report.toInvite });
		const stop = (error: Error | undefined, errors: readonly ImportError[]) => {
			setView((now) => ({
				step: "stopped",
				checked,
				left: "left" in now ? now.left : 0,
				error,
				errors,
			}));
		};
		importChecked.mutate(
			{
				checked,
				signal,
				onInvited: (left) =>
					setView((now) => (now.step === "running" ? { ...now, left } : now)),
			},
			{
				onSuccess: (outcome) => {
					if (outcome.saved) {
						show({ step: "done", checked, chart: outcome.chart });
					} else stop(undefined, outcome.errors);
				},
				onError: (error) => stop(error, []),
			},
		);
	}

	const backToFiles = () => {
		// A new check under way would lead to its report.
		check.reset();
		setCheckError(undefined);
		show({ step: "files" });
	};
	const otherFiles = (
		<Button
			type="button"
			v="outline"
			className="min-h-11"
			onClick={backToFiles}
		>
			{m.import_back()}
		</Button>
	);

	return (
		<div className="grid gap-5 p-4 sm:p-6 md:p-8">
			<Steps current={stepOf[view.step]} />
			{view.step === "files" && (
				<FilesStep
					chosen={chosen}
					fileErrors={fileErrors}
					error={checkError}
					checking={check.isPending}
					arriving={moved}
					onChoose={choose}
					onCheck={() => checkFiles(chosen)}
				/>
			)}
			{view.step === "report" && (
				<ReportStep
					checked={view.checked}
					canInvite={canInvite}
					onConfirm={() => start(view.checked)}
				>
					{otherFiles}
				</ReportStep>
			)}
			{view.step === "running" && (
				<Running total={view.checked.report.toInvite} left={view.left} />
			)}
			{view.step === "stopped" && (
				<>
					<div className="grid max-w-3xl gap-2 text-sm text-text-col">
						<StepTitle>{m.import_stopped()}</StepTitle>
						{view.error && (
							<p className="font-semibold text-red-text">
								{errorMessage(view.error)}
							</p>
						)}
						{view.checked.report.toInvite > 0 && (
							<p>{invited(view.checked.report.toInvite, view.left)}</p>
						)}
						<p>{m.import_stoppedText()}</p>
						{checkError !== undefined && (
							<p role="alert" className="font-semibold text-red-text">
								{checkError}
							</p>
						)}
					</div>
					<div className="flex flex-wrap gap-2">
						<CheckButton
							checking={check.isPending}
							onClick={() => checkFiles(view.checked.files)}
						>
							{m.import_recheck()}
						</CheckButton>
						{otherFiles}
					</div>
					{view.errors.length > 0 && <ErrorTable errors={view.errors} />}
				</>
			)}
			{view.step === "done" && (
				<>
					<div className="grid gap-2 text-sm text-text-col">
						<StepTitle>{m.import_done()}</StepTitle>
						<p>{m.import_doneText()}</p>
					</div>
					<Counts
						files={view.checked.files}
						report={{ ...view.chart, toInvite: view.checked.report.toInvite }}
					/>
					<div className="flex flex-wrap gap-2">
						<Link
							to="/organization"
							className="inline-flex min-h-11 items-center rounded-lg bg-accent px-3.5 text-[13px] font-semibold text-on-accent"
						>
							{m.import_seeChart()}
						</Link>
						<Button
							type="button"
							v="outline"
							className="min-h-11"
							onClick={() => {
								setChosen({});
								backToFiles();
							}}
						>
							{m.import_again()}
						</Button>
					</div>
				</>
			)}
			<LeaveGuard running={running} />
		</div>
	);
}

/** The files that a failed check is about, with why, or `undefined` when it's about none. */
function refusedFiles(error: Error): FileErrors | undefined {
	if (error instanceof UnreadableFileError) {
		return { [error.file]: m.import_unreadable() };
	}
	if (!(error instanceof ApiError)) return undefined;
	const refused = importFiles.flatMap((kind) => {
		const code = error.fieldErrors[kind];
		return code === undefined ? [] : [[kind, messageForCode(code)]];
	});
	return refused.length > 0 ? Object.fromEntries(refused) : undefined;
}

const invited = (total: number, left: number) =>
	m.import_invited({
		done: formatNumber(total - left, getLocale()),
		total: formatNumber(total, getLocale()),
	});

function Steps({ current }: { current: number }) {
	const steps = [
		m.import_stepFiles(),
		m.import_stepCheck(),
		m.import_stepImport(),
	];
	return (
		<ol
			aria-label={m.import_steps()}
			className="flex flex-wrap gap-x-5 gap-y-2 text-sm"
		>
			{steps.map((label, index) => (
				<li
					key={label}
					aria-current={index === current ? "step" : undefined}
					className="group flex items-center gap-2 text-muted aria-[current]:font-bold aria-[current]:text-text-col"
				>
					<span className="grid size-6 place-items-center rounded-full border border-border bg-surf text-xs font-bold text-text-col group-aria-[current]:border-transparent group-aria-[current]:bg-accent group-aria-[current]:text-on-accent">
						{index + 1}
					</span>
					{label}
				</li>
			))}
		</ol>
	);
}

/** The import under way: the invitations, a group at a time, then the org chart. */
function Running({ total, left }: { total: number; left: number }) {
	return (
		<div className="grid max-w-3xl gap-3 text-sm text-text-col">
			<StepTitle>{m.import_running()}</StepTitle>
			<p>{m.import_runningText()}</p>
			{total > 0 && (
				<progress
					aria-labelledby="import-progress"
					max={total}
					value={total - left}
					className="h-3 w-full overflow-hidden rounded-full border border-border"
				/>
			)}
			<p id="import-progress" role="status">
				{left > 0 ? invited(total, left) : m.import_saving()}
			</p>
		</div>
	);
}

/** Asks before leaving an import under way: a link of the page, or with the browser's own dialog, the tab. */
function LeaveGuard({ running }: { running: boolean }) {
	useEffect(() => {
		// The dialog tries again when it shows.
		loadConfirmDialog().catch(() => {});
	}, []);
	const blocker = useBlocker({
		shouldBlockFn: () => running,
		enableBeforeUnload: running,
		withResolver: true,
	});
	// The import ended while the dialog was open: there's nothing to stop any more, and its result to read.
	// Without an answer, the dialog would come back with the next import.
	useEffect(() => {
		if (!running && blocker.status === "blocked") blocker.reset();
	}, [running, blocker]);

	if (!running || blocker.status !== "blocked") return null;
	return (
		<Suspense>
			<ConfirmDialog
				title={m.import_leaveTitle()}
				text={m.import_leaveText()}
				submitLabel={m.import_leave()}
				onConfirm={async () => blocker.proceed()}
				error={null}
				onClose={blocker.reset}
			/>
		</Suspense>
	);
}
