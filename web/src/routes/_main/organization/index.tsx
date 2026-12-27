import { createFileRoute } from "@tanstack/react-router";
import PageError from "#/components/PageError";
import { OrgChart } from "#/features/organization/OrgChart";
import { unitQuery, unitsQuery } from "#/features/organization/queries";

type OrganizationSearch = {
	/** The id of the unit that shows. */
	unit?: string;
};

// Every user reads the org chart (`organization.read`).
export const Route = createFileRoute("/_main/organization/")({
	validateSearch: (search: Record<string, unknown>): OrganizationSearch => ({
		unit:
			typeof search.unit === "string" && search.unit !== ""
				? search.unit
				: undefined,
	}),
	loaderDeps: ({ search: { unit } }) => ({ unit }),
	loader: async ({ context: { queryClient }, deps: { unit } }) => {
		// The page doesn't wait for the unit: it says itself how that goes.
		if (unit !== undefined) void queryClient.prefetchQuery(unitQuery(unit));
		await queryClient.ensureQueryData(unitsQuery);
	},
	component: OrganizationPage,
	errorComponent: PageError,
});

function OrganizationPage() {
	const { unit } = Route.useSearch();
	return <OrgChart unitId={unit} />;
}
