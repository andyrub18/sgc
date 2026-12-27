import { useSuspenseQuery } from "@tanstack/react-query";
import { Link, useNavigate } from "@tanstack/react-router";
import { Network } from "lucide-react";
import { useEffect, useRef } from "react";
import EmptyState from "#/components/EmptyState";
import TreeView from "#/components/TreeView";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { m } from "#/paraglide/messages";
import { unitsQuery } from "./queries";
import { UnitDetails } from "./UnitDetails";
import { UnitLinks, VacantCount } from "./UnitLinks";

type OrgChartProps = {
	/** The unit in the address. */
	unitId: string | undefined;
};

/**
 * The org chart. From 1024 px, the tree and the selected unit side by side, each scrolling on its own. On a smaller screen, one unit at a time,
 * with links to its sub-units and to the units above it. The address holds the unit, so the browser's Back goes back to the one before.
 */
export function OrgChart({ unitId }: OrgChartProps) {
	const {
		data: { items: units },
	} = useSuspenseQuery(unitsQuery);
	const navigate = useNavigate();
	const heading = useRef<HTMLHeadingElement>(null);

	// A link of the small screens goes away with the unit it was on, and the focus with it: it moves to the unit that shows instead,
	// which a screen reader then reads. The tree's row, which stays, keeps it. The router scrolls: to the top, or with Back to where the page was.
	const shownId = useRef(unitId);
	useEffect(() => {
		if (shownId.current === unitId) return;
		shownId.current = unitId;
		if (document.activeElement === document.body) {
			heading.current?.focus({ preventScroll: true });
		}
	}, [unitId]);

	if (units.length === 0) return <EmptyChart />;

	return (
		<div className="lg:grid lg:h-full lg:grid-cols-[minmax(20rem,2fr)_3fr]">
			<div className="hidden overflow-auto border-e border-border bg-surf p-3 lg:block">
				<TreeView
					label={m.organization_chart()}
					items={units}
					selectedId={unitId ?? null}
					onSelect={(unit) =>
						void navigate({ to: "/organization", search: { unit: unit.id } })
					}
				>
					{(unit) => (
						// The count goes under the name when both don't fit.
						<span className="flex flex-wrap items-center gap-x-2 gap-y-1 py-1.5">
							<span className="flex-1 basis-32">{unit.name}</span>
							<VacantCount unit={unit} />
						</span>
					)}
				</TreeView>
			</div>
			{/* The router scrolls it back to the top for another unit (`router.tsx`). */}
			<div id="org-unit" className="p-4 sm:p-6 lg:overflow-auto">
				{unitId === undefined ? (
					<>
						<section aria-labelledby="org-chart" className="lg:hidden">
							<h2
								ref={heading}
								id="org-chart"
								tabIndex={-1}
								className="mb-3 text-lg font-black text-text-col outline-none"
							>
								{m.organization_chart()}
							</h2>
							<UnitLinks units={units} parentId={null} />
						</section>
						<div className="hidden lg:block">
							<EmptyState icon={Network} title={m.organization_choose()} />
						</div>
					</>
				) : (
					<UnitDetails unitId={unitId} units={units} heading={heading} />
				)}
			</div>
		</div>
	);
}

/** No unit yet: whoever can import the org chart goes to the import, the others learn who can. */
function EmptyChart() {
	const canImport = can(useSignedInUser(), permissions.organizationImport);
	return (
		<div className="p-4 sm:p-6 md:p-8">
			<EmptyState
				icon={Network}
				title={m.organization_empty()}
				description={
					canImport ? m.organization_emptyImport() : m.organization_emptyAsk()
				}
				action={
					canImport && (
						<Link
							to="/organization/import"
							className="inline-flex min-h-11 items-center rounded-lg bg-accent px-4 text-sm font-bold text-on-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text"
						>
							{m.organization_import()}
						</Link>
					)
				}
			/>
		</div>
	);
}
