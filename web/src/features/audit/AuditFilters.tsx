import { useRef, useState } from "react";
import Button from "#/components/Button";
import DateField from "#/components/DateField";
import Field from "#/components/Field";
import { selectClass } from "#/components/input";
import { m } from "#/paraglide/messages";
import { actionAreas, actionLabel } from "./actions";
import type { AuditFilter } from "./filter";
import type { AuditShown } from "./shown";

type AuditFiltersProps = {
	filter: AuditFilter;
	/** Gets what changes in the filter: `undefined` takes a part of it away. */
	onShow: (next: AuditShown) => void;
};

/** What narrows the audit log: an action or a whole area, and the first and last days. Each applies as soon as it's chosen. */
export function AuditFilters({ filter, onShow }: AuditFiltersProps) {
	const { action, from, to, reversed } = filter;
	const actionRef = useRef<HTMLSelectElement>(null);
	// The date fields start again once cleared: one may hold half a date, which the filter doesn't know.
	const [clears, setClears] = useState(0);

	return (
		<search className="@container">
			<div className="grid items-start gap-4 @2xl:grid-cols-2 @4xl:grid-cols-3">
				<Field id="audit-action" label={m.audit_col_action()}>
					{() => (
						<select
							ref={actionRef}
							id="audit-action"
							value={action ?? ""}
							onChange={({ target: { value } }) =>
								onShow({ action: value || undefined })
							}
							className={selectClass}
						>
							<option value="">{m.audit_allActions()}</option>
							{actionAreas.map(({ area, label, actions }) => (
								<optgroup key={area} label={label()}>
									{actions.length > 1 && (
										<option value={area}>
											{m.audit_allOf({ area: label() })}
										</option>
									)}
									{actions.map((code) => (
										<option key={code} value={code}>
											{actionLabel(code)}
										</option>
									))}
								</optgroup>
							))}
						</select>
					)}
				</Field>
				<DateField
					key={`from-${clears}`}
					id="audit-from"
					label={m.audit_from()}
					value={from}
					onChange={(day) => onShow({ from: day ?? undefined })}
				/>
				<DateField
					key={`to-${clears}`}
					id="audit-to"
					label={m.audit_to()}
					error={reversed ? "period.reversed" : undefined}
					value={to}
					onChange={(day) => onShow({ to: day ?? undefined })}
				/>
				{(action ?? from ?? to) !== null && (
					<Button
						type="button"
						v="outline"
						className="min-h-11 justify-self-start @2xl:col-span-full"
						onClick={() => {
							// The button goes away with the filter.
							actionRef.current?.focus();
							setClears((count) => count + 1);
							onShow({ action: undefined, from: undefined, to: undefined });
						}}
					>
						{m.audit_clear()}
					</Button>
				)}
			</div>
		</search>
	);
}
