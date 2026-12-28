import { Download, FileText, Upload, X } from "lucide-react";
import { useRef } from "react";
import Button from "#/components/Button";
import Card from "#/components/Card";
import { m } from "#/paraglide/messages";
import {
	type ChosenFiles,
	fileColumns,
	fileDescriptions,
	fileLabels,
	type ImportFile,
	importFiles,
	templateUrl,
} from "./files";
import { StepTitle } from "./StepTitle";

type FilesStepProps = {
	chosen: ChosenFiles;
	/** Why a file can't be sent, or was refused. */
	fileErrors: Partial<Record<ImportFile, string>>;
	/** Why the check failed, when no file is at fault. */
	error: string | undefined;
	checking: boolean;
	arriving: boolean;
	onChoose: (kind: ImportFile, file: File | undefined) => void;
	onCheck: () => void;
};

/** Moves the focus to a file that has to be chosen again. */
export const focusFile = (kind: ImportFile) =>
	document.getElementById(`import-${kind}-choose`)?.focus();

/** The first step: the files, with a template to download for each. */
export function FilesStep({
	chosen,
	fileErrors,
	error,
	checking,
	arriving,
	onChoose,
	onCheck,
}: FilesStepProps) {
	return (
		<>
			<div className="grid max-w-3xl gap-2 text-sm text-text-col">
				<StepTitle arriving={arriving}>{m.import_stepFiles()}</StepTitle>
				<p>{m.import_intro()}</p>
				<p>{m.import_rules()}</p>
			</div>
			<div className="grid items-start gap-4 lg:grid-cols-3">
				{importFiles.map((kind) => (
					<FileChoice
						key={kind}
						kind={kind}
						file={chosen[kind]}
						error={fileErrors[kind]}
						onChoose={(file) => onChoose(kind, file)}
					/>
				))}
			</div>
			{error !== undefined && (
				<p role="alert" className="text-sm font-semibold text-red-text">
					{error}
				</p>
			)}
			<CheckButton checking={checking} onClick={onCheck}>
				{m.import_check()}
			</CheckButton>
		</>
	);
}

type CheckButtonProps = {
	checking: boolean;
	onClick: () => void;
	children: string;
};

/** It keeps the focus while it checks, so it isn't `disabled`. */
export function CheckButton({ checking, onClick, children }: CheckButtonProps) {
	return (
		<div>
			<Button
				type="button"
				aria-disabled={checking}
				className="min-h-11 aria-disabled:cursor-default aria-disabled:opacity-50"
				onClick={() => {
					if (!checking) onClick();
				}}
			>
				{checking ? m.import_checking() : children}
			</Button>
			<p role="status" className="sr-only">
				{checking && m.import_checking()}
			</p>
		</div>
	);
}

type FileChoiceProps = {
	kind: ImportFile;
	file: File | undefined;
	error: string | undefined;
	onChoose: (file: File | undefined) => void;
};

const linkButton =
	"inline-flex min-h-11 items-center gap-1.5 text-[13px] font-semibold text-accent-text underline underline-offset-2 cursor-pointer";

function FileChoice({ kind, file, error, onChoose }: FileChoiceProps) {
	const id = `import-${kind}`;
	const input = useRef<HTMLInputElement>(null);
	// "Choose a file" alone would be the name of three buttons.
	const named = (name: string) => ({
		id: `${id}-${name}`,
		"aria-labelledby": `${id}-${name} ${id}-title`,
	});
	return (
		<Card className="grid gap-3 p-4">
			<div className="grid gap-1">
				<h3 id={`${id}-title`} className="font-extrabold text-text-col">
					{fileLabels[kind]()}
				</h3>
				<p className="text-sm text-muted">{fileDescriptions[kind]()}</p>
			</div>
			{/* The browser writes this control in its own language: the button below opens it. */}
			<input
				ref={input}
				type="file"
				accept=".csv,text/csv"
				hidden
				onChange={({ currentTarget }) => {
					const picked = currentTarget.files?.[0];
					if (picked) onChoose(picked);
					// The same file, once corrected, can then be chosen again.
					currentTarget.value = "";
				}}
			/>
			<div>
				<div className="flex flex-wrap items-center gap-x-4 gap-y-1">
					<Button
						{...named("choose")}
						type="button"
						v="outline"
						className="min-h-11"
						icon={<Upload size={16} aria-hidden="true" />}
						aria-describedby={`${id}-file ${id}-error`}
						onClick={() => input.current?.click()}
					>
						{m.import_choose()}
					</Button>
					<a
						{...named("template")}
						href={templateUrl(kind)}
						download={`${kind}.csv`}
						className={linkButton}
					>
						<Download size={16} aria-hidden="true" />
						{m.import_template()}
					</a>
				</div>
				<div className="flex items-center justify-between gap-3 text-sm text-text-col">
					<p
						id={`${id}-file`}
						aria-live="polite"
						className="flex min-w-0 items-center gap-2"
					>
						{file && (
							<>
								<FileText size={16} aria-hidden="true" className="shrink-0" />
								<span className="min-w-0 wrap-anywhere">{file.name}</span>
							</>
						)}
					</p>
					{file && (
						<button
							{...named("remove")}
							type="button"
							className={linkButton}
							onClick={() => {
								// The button goes away with the file.
								focusFile(kind);
								onChoose(undefined);
							}}
						>
							<X size={16} aria-hidden="true" />
							{m.import_remove()}
						</button>
					)}
				</div>
				<p
					id={`${id}-error`}
					aria-live="polite"
					className="text-sm font-semibold text-red-text"
				>
					{error}
				</p>
			</div>
			<details className="text-sm text-text-col">
				<summary
					{...named("columns")}
					className="min-h-11 cursor-pointer content-center font-semibold text-accent-text"
				>
					{m.import_columns()}
				</summary>
				<dl className="grid gap-2 pb-1">
					{fileColumns[kind].map(([name, help]) => (
						<div key={name}>
							<dt className="font-mono text-xs font-bold">{name}</dt>
							<dd className="text-muted">{help()}</dd>
						</div>
					))}
				</dl>
			</details>
		</Card>
	);
}
