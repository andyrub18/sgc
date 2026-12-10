import { createFileRoute } from "@tanstack/react-router";
import { m } from "#/paraglide/messages";

export const Route = createFileRoute("/_main/dashboard")({
	component: Dashboard,
});

// G6 adds the welcome and the tenant's name.
function Dashboard() {
	return (
		<div className="p-8">
			<h1 className="text-2xl font-bold text-text-col">{m.nav_dashboard()}</h1>
		</div>
	);
}
