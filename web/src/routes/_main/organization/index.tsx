import { createFileRoute } from "@tanstack/react-router";
import PageError from "#/components/PageError";
import type { Place } from "#/features/organization/actions";
import { OrgChart } from "#/features/organization/OrgChart";
import {
	positionQuery,
	unitQuery,
	unitsQuery,
} from "#/features/organization/queries";
import { positionRolesQuery } from "#/features/roles/queries";
import { can, permissions } from "#/features/session/permissions";

const id = (value: unknown) =>
	typeof value === "string" && value !== "" ? value : undefined;

// Every user reads the org chart (`organization.read`).
export const Route = createFileRoute("/_main/organization/")({
	validateSearch: (search: Record<string, unknown>): Place => ({
		unit: id(search.unit),
		position: id(search.position),
	}),
	loaderDeps: ({ search: { unit, position } }) => ({ unit, position }),
	loader: async ({
		context: { queryClient, user },
		deps: { unit, position },
	}) => {
		// The page doesn't wait for what it shows next to the tree: it says itself how that goes.
		if (position !== undefined) {
			void queryClient.prefetchQuery(positionQuery(position));
			if (can(user, permissions.rolesRead)) {
				void queryClient.prefetchQuery(positionRolesQuery(position));
			}
		} else if (unit !== undefined) {
			void queryClient.prefetchQuery(unitQuery(unit));
		}
		await queryClient.ensureQueryData(unitsQuery);
	},
	component: OrganizationPage,
	errorComponent: PageError,
});

function OrganizationPage() {
	return <OrgChart place={Route.useSearch()} />;
}
