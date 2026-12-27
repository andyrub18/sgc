import { createFileRoute } from "@tanstack/react-router";
import { Users } from "lucide-react";
import EmptyState from "#/components/EmptyState";
import PageError from "#/components/PageError";
import { permissions, requirePermission } from "#/features/session/permissions";
import { m } from "#/paraglide/messages";

export const Route = createFileRoute("/_main/users/")({
	beforeLoad: requirePermission(permissions.usersRead),
	component: UsersPage,
	errorComponent: PageError,
});

// The page itself comes with Phase 1's E8.
function UsersPage() {
	return (
		<div className="p-4 sm:p-6 md:p-8">
			<EmptyState icon={Users} title={m.page_comingSoon()} />
		</div>
	);
}
