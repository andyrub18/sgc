import type { ReactNode } from "react";
import Button from "#/components/Button";
import { formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import { Counts } from "./Counts";
import { ErrorTable } from "./ErrorTable";
import type { CheckedFiles } from "./queries";
import { changesNothing, isUnread } from "./report";
import { StepTitle } from "./StepTitle";

type ReportStepProps = {
	checked: CheckedFiles;
	canInvite: boolean;
	onConfirm: () => void;
	/** The way back to the files. */
	children: ReactNode;
};

/** The second step: what the import would do, or the errors that keep it from being done. */
export function ReportStep({
	checked: { files, report },
	canInvite,
	onConfirm,
	children,
}: ReportStepProps) {
	const { errors, toInvite } = report;
	const count = formatNumber(toInvite, getLocale());
	const mayConfirm = errors.length === 0 && (toInvite === 0 || canInvite);
	return (
		<>
			<div className="grid max-w-3xl gap-2 text-sm text-text-col">
				<StepTitle>
					{errors.length === 0
						? m.import_ready()
						: m.import_errors({
								count: formatNumber(errors.length, getLocale()),
							})}
				</StepTitle>
				<p>
					{errors.length > 0
						? m.import_errorsText()
						: changesNothing(report)
							? m.import_noChange()
							: m.import_readyText()}
				</p>
				{isUnread(report) && <p>{m.import_unread()}</p>}
			</div>
			{!isUnread(report) && <Counts files={files} report={report} />}
			{errors.length === 0 && toInvite > 0 && (
				<p className="max-w-3xl text-sm font-semibold text-text-col">
					{canInvite
						? m.import_willInvite({ count })
						: m.import_cannotInvite({ count })}
				</p>
			)}
			<div className="flex flex-wrap gap-2">
				{mayConfirm && (
					<Button type="button" className="min-h-11" onClick={onConfirm}>
						{m.import_confirm()}
					</Button>
				)}
				{children}
			</div>
			{errors.length > 0 && <ErrorTable errors={errors} />}
		</>
	);
}
