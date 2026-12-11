import { createFileRoute } from "@tanstack/react-router";
import { Lock } from "lucide-react";
import EmptyState from "#/components/EmptyState";
import { AuditLog } from "#/features/audit/AuditLog";
import { auditEntriesQuery, auditPageParams } from "#/features/audit/queries";
import { VerifyChain } from "#/features/audit/VerifyChain";
import { can, permissions } from "#/features/session/permissions";
import { currentUserQuery } from "#/features/session/queries";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { m } from "#/paraglide/messages";

export const Route = createFileRoute("/_main/audit")({
	// Starts loading the first page with the route (and on hover, through the router's preloading). A failure shows on the page.
	loader: async ({ context }) => {
		const user = context.queryClient.getQueryData(currentUserQuery.queryKey);
		if (user && can(user, permissions.auditRead)) {
			await context.queryClient.prefetchQuery(
				auditEntriesQuery(auditPageParams()),
			);
		}
	},
	component: AuditPage,
});

// Only a user with audit.read reads the log (sgc-admin in Phase 0), and only one with audit.verify verifies it. The API checks both again.
function AuditPage() {
	const user = useSignedInUser();

	if (!can(user, permissions.auditRead)) {
		return (
			<div className="p-4 sm:p-6 md:p-8">
				<EmptyState icon={Lock} title={m.audit_noAccess()} />
			</div>
		);
	}

	return (
		<div className="grid gap-4 p-4 sm:p-6 md:p-8">
			{can(user, permissions.auditVerify) && <VerifyChain />}
			<AuditLog />
		</div>
	);
}
