import { Link } from "@tanstack/react-router";
import { Lock } from "lucide-react";
import { m } from "#/paraglide/messages";
import EmptyState from "./EmptyState";

/** A shell page the user may not open: its address typed by hand, or a permission they no longer have. */
export default function Forbidden() {
	return (
		<div className="p-4 sm:p-6 md:p-8">
			<EmptyState
				icon={Lock}
				title={m.forbidden_title()}
				description={m.forbidden_desc()}
				action={
					<Link
						to="/dashboard"
						className="inline-flex min-h-11 items-center rounded-lg border border-border bg-surf2 px-4 text-sm font-bold text-text-col hover:border-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text"
					>
						{m.notFound_home()}
					</Link>
				}
			/>
		</div>
	);
}
