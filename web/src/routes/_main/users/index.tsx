import { createFileRoute } from "@tanstack/react-router";
import PageError from "#/components/PageError";
import { permissions, requirePermission } from "#/features/session/permissions";
import { usersQuery } from "#/features/users/queries";
import { usersShown } from "#/features/users/shown";
import { UserList } from "#/features/users/UserList";

export const Route = createFileRoute("/_main/users/")({
	validateSearch: usersShown,
	beforeLoad: requirePermission(permissions.usersRead),
	loaderDeps: ({ search: { search, show } }) => ({ search, show }),
	loader: ({ context: { queryClient }, deps }) => {
		// The page doesn't wait for the list: it says itself how that goes.
		void queryClient.prefetchInfiniteQuery(usersQuery(deps));
	},
	component: UsersPage,
	errorComponent: PageError,
});

function UsersPage() {
	return <UserList shown={Route.useSearch()} />;
}
