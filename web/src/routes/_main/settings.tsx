import { createFileRoute } from "@tanstack/react-router";
import { m } from "#/paraglide/messages";

export const Route = createFileRoute("/_main/settings")({
	component: SettingsPage,
});

// G6 builds the page: Branding, read-only without `tenancy.branding.manage`. G5 adds the route for the nav and the tour.
function SettingsPage() {
	return (
		<div className="p-8">
			<h1 className="text-2xl font-bold text-text-col">{m.nav_settings()}</h1>
		</div>
	);
}
