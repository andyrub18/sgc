import { type ReactNode, type SubmitEvent, useState } from "react";
import { flushSync } from "react-dom";
import { errorMessage } from "#/api/error-messages";
import { m } from "#/paraglide/messages";
import type { OnClose } from "#/types";
import Button from "./Button";

type DialogFormProps = {
	/** Checks the fields and saves. It resolves once that's over, refused or not: `error` and the fields say what went wrong. */
	onSubmit: () => Promise<unknown>;
	/** Why the save was refused, unless a field says it. */
	error: Error | null;
	submitLabel: string;
	/** "Cancel" by default. */
	cancelLabel?: string;
	/** What it does can't be undone. */
	danger?: boolean;
	onCancel: OnClose;
	children: ReactNode;
};

/** The form of a `Modal`: its fields, then why the save was refused, and the buttons. After a refusal, the focus goes to the first field to correct. */
export default function DialogForm({
	onSubmit,
	error,
	submitLabel,
	cancelLabel = m.c_cancel(),
	danger = false,
	onCancel,
	children,
}: DialogFormProps) {
	const [saving, setSaving] = useState(false);

	async function submit(event: SubmitEvent<HTMLFormElement>) {
		event.preventDefault();
		const form = event.currentTarget;
		const { submitter } = event.nativeEvent;
		setSaving(true);
		await onSubmit();
		// The button works again before it can take the focus, which it lost while it was disabled.
		flushSync(() => setSaving(false));
		const invalid = form.querySelector<HTMLElement>('[aria-invalid="true"]');
		// A group of radio buttons doesn't take the focus itself.
		if (invalid) (invalid.querySelector("input") ?? invalid).focus();
		else if (document.activeElement === document.body) submitter?.focus();
	}

	return (
		<form noValidate onSubmit={submit} className="grid gap-5">
			{children}
			{error && (
				<p role="alert" className="text-sm text-red-text">
					{errorMessage(error)}
				</p>
			)}
			<div className="flex flex-wrap justify-end gap-2">
				<Button
					type="button"
					v="outline"
					className="min-h-11"
					onClick={onCancel}
				>
					{cancelLabel}
				</Button>
				<Button
					type="submit"
					v={danger ? "danger" : "primary"}
					disabled={saving}
					className="min-h-11"
				>
					{saving ? m.c_saving() : submitLabel}
				</Button>
			</div>
		</form>
	);
}
