import { LogOut } from "lucide-react";
import { errorMessage } from "#/api/error-messages";
import { m } from "#/paraglide/messages";
import { useSignOut } from "./queries";

/**
 * Ends the session, then leaves for the identity provider, which ends its own and comes back to the landing page (ADR-0006).
 * Its error takes a line of its own, so the parent lays it out with `flex-wrap`.
 */
export function SignOutButton() {
	const signOut = useSignOut();

	return (
		<>
			<button
				type="button"
				onClick={() => signOut.mutate()}
				// Still disabled once it succeeded: the browser is leaving for the identity provider.
				disabled={signOut.isPending || signOut.isSuccess}
				aria-label={m.nav_logout()}
				title={m.nav_logout()}
				className="w-11 h-11 shrink-0 rounded-lg flex items-center justify-center text-muted hover:bg-surf2 hover:text-red-text transition-colors cursor-pointer disabled:opacity-60 disabled:cursor-wait focus-visible:outline-2 focus-visible:outline-accent-text"
			>
				<LogOut size={15} />
			</button>
			{signOut.isError && (
				<p role="alert" className="basis-full text-xs text-red-text">
					{errorMessage(signOut.error)}
				</p>
			)}
		</>
	);
}
