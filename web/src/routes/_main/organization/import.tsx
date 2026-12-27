import { createFileRoute } from "@tanstack/react-router";
import { Network } from "lucide-react";
import EmptyState from "#/components/EmptyState";
import PageError from "#/components/PageError";
import { permissions, requirePermission } from "#/features/session/permissions";
import { m } from "#/paraglide/messages";

export const Route = createFileRoute("/_main/organization/import")({
	beforeLoad: requirePermission(permissions.organizationImport),
	component: ImportPage,
	errorComponent: PageError,
});

// The import itself comes with Phase 1's E7.
function ImportPage() {
	return (
		<div className="p-4 sm:p-6 md:p-8">
			<EmptyState icon={Network} title={m.page_comingSoon()} />
		</div>
	);
}
