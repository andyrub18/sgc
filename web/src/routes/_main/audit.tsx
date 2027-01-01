import { createFileRoute } from "@tanstack/react-router";
import PageError from "#/components/PageError";
import { AuditLog } from "#/features/audit/AuditLog";
import { auditFilter, filterParams } from "#/features/audit/filter";
import { auditEntriesQuery, auditPageParams } from "#/features/audit/queries";
import { auditShown } from "#/features/audit/shown";
import { VerifyChain } from "#/features/audit/VerifyChain";
import {
	can,
	permissions,
	requirePermission,
} from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";

export const Route = createFileRoute("/_main/audit")({
	validateSearch: auditShown,
	beforeLoad: requirePermission(permissions.auditRead),
	loaderDeps: ({ search: { action, from, to } }) => ({ action, from, to }),
	// Starts loading the first page with the route (and on hover, through the router's preloading). A failure shows on the page, which doesn't wait.
	loader: ({ context: { queryClient }, deps }) => {
		const filter = filterParams(auditFilter(deps));
		void queryClient.prefetchQuery(auditEntriesQuery(auditPageParams(filter)));
	},
	component: AuditPage,
	errorComponent: PageError,
});

// Only a user with audit.read at Tenant scope reads the log, and only one with audit.verify verifies it. The API checks both again.
function AuditPage() {
	const user = useSignedInUser();

	return (
		<div className="grid gap-4 p-4 sm:p-6 md:p-8">
			{can(user, permissions.auditVerify) && <VerifyChain />}
			<AuditLog shown={Route.useSearch()} />
		</div>
	);
}
