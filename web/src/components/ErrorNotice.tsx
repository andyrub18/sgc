import { errorMessage } from "#/api/error-messages";
import { m } from "#/paraglide/messages";

type ErrorNoticeProps = {
	error: unknown;
	onRetry: () => void;
};

/** A part of a page whose data couldn't be loaded: why, and a button that asks for it again. For a whole page, `PageError`. */
export default function ErrorNotice({ error, onRetry }: ErrorNoticeProps) {
	return (
		<div
			role="alert"
			className="flex flex-wrap items-center gap-3 rounded-xl border border-border bg-red-light px-4 py-3 text-sm text-red-text"
		>
			<p className="min-w-0 flex-1 basis-60">{errorMessage(error)}</p>
			<button
				type="button"
				onClick={onRetry}
				className="min-h-11 rounded-lg border border-border bg-surf px-4 text-sm font-bold text-text-col cursor-pointer hover:border-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text"
			>
				{m.c_retry()}
			</button>
		</div>
	);
}
