import { createFileRoute } from "@tanstack/react-router";
import { m } from "#/paraglide/messages";

export const Route = createFileRoute("/_main/audit")({
	component: AuditLog,
});

// G6 builds the page: the entries, with server paging, and Verify chain. G5 adds the route for the nav and the tour.
function AuditLog() {
	return (
		<div className="p-8">
			<h1 className="text-2xl font-bold text-text-col">{m.nav_audit()}</h1>
		</div>
	);
}
