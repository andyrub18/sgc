import { createFileRoute } from "@tanstack/react-router";
import { ShieldCheck } from "lucide-react";
import EmptyState from "#/components/EmptyState";
import PageError from "#/components/PageError";
import { permissions, requirePermission } from "#/features/session/permissions";
import { m } from "#/paraglide/messages";

export const Route = createFileRoute("/_main/roles/")({
	beforeLoad: requirePermission(permissions.rolesRead),
	component: RolesPage,
	errorComponent: PageError,
});

// The page itself comes with Phase 1's E9.
function RolesPage() {
	return (
		<div className="p-4 sm:p-6 md:p-8">
			<EmptyState icon={ShieldCheck} title={m.page_comingSoon()} />
		</div>
	);
}
