import { type ErrorComponentProps, useRouter } from "@tanstack/react-router";
import { AlertCircle } from "lucide-react";
import { errorMessage } from "#/api/error-messages";
import { m } from "#/paraglide/messages";

/** A shell page whose data couldn't be loaded: why, and a button that loads it again. The shell stays around it. */
export default function PageError({ error }: ErrorComponentProps) {
	const router = useRouter();

	return (
		<div className="p-4 sm:p-6 md:p-8">
			<div
				role="alert"
				className="max-w-lg rounded-xl border border-border bg-surf p-5"
			>
				<div className="flex items-start gap-3">
					<AlertCircle
						size={20}
						aria-hidden="true"
						className="mt-0.5 shrink-0 text-red-text"
					/>
					<div>
						<h2 className="text-base font-bold text-text-col">
							{m.page_errorTitle()}
						</h2>
						<p className="mt-1 text-sm text-muted">{errorMessage(error)}</p>
						<button
							type="button"
							onClick={() => router.invalidate()}
							className="mt-4 min-h-11 rounded-lg border border-border bg-surf2 px-4 text-sm font-bold text-text-col hover:border-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text cursor-pointer"
						>
							{m.c_retry()}
						</button>
					</div>
				</div>
			</div>
		</div>
	);
}
