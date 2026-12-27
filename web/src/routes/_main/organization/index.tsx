import { createFileRoute } from "@tanstack/react-router";
import { Network } from "lucide-react";
import EmptyState from "#/components/EmptyState";
import { m } from "#/paraglide/messages";

export const Route = createFileRoute("/_main/organization/")({
	component: OrganizationPage,
});

// Every user reads the org chart (`organization.read`). The page itself comes with Phase 1's E5.
function OrganizationPage() {
	return (
		<div className="p-4 sm:p-6 md:p-8">
			<EmptyState icon={Network} title={m.page_comingSoon()} />
		</div>
	);
}
