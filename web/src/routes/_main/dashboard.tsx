import { createFileRoute } from "@tanstack/react-router";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { m } from "#/paraglide/messages";

export const Route = createFileRoute("/_main/dashboard")({
	component: Dashboard,
});

// The TopBar holds the page's h1, so the page starts at h2.
function Dashboard() {
	const user = useSignedInUser();

	return (
		<div className="p-4 sm:p-6 md:p-8">
			<p className="text-xs font-bold uppercase tracking-widest text-subtle">
				{user.tenant.displayName}
			</p>
			<h2 className="mt-1 text-2xl font-black tracking-tight text-text-col break-words">
				{m.dashboard_welcome({ name: user.displayName })}
			</h2>
		</div>
	);
}
