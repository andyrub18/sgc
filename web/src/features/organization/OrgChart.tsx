import { useSuspenseQuery } from "@tanstack/react-query";
import { Link, useNavigate } from "@tanstack/react-router";
import { Network, Plus } from "lucide-react";
import { lazy, Suspense, useEffect, useRef, useState } from "react";
import Button from "#/components/Button";
import EmptyState from "#/components/EmptyState";
import Modal from "#/components/Modal";
import Skeleton from "#/components/Skeleton";
import TreeView from "#/components/TreeView";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { m } from "#/paraglide/messages";
import { unitsQuery } from "./queries";
import { UnitDetails } from "./UnitDetails";
import { UnitLinks, VacantCount } from "./UnitLinks";
import { actionTitle, type UnitAction } from "./unit-actions";

const UnitDialog = lazy(() => import("./UnitDialog"));

type OrgChartProps = {
	/** The unit in the address. */
	unitId: string | undefined;
};

/**
 * The org chart. From 1024 px, the tree and the selected unit side by side, each scrolling on its own. On a smaller screen, one unit at a time,
 * with links to its sub-units and to the units above it. The address holds the unit, so the browser's Back goes back to the one before.
 */
export function OrgChart({ unitId }: OrgChartProps) {
	const { data: tree } = useSuspenseQuery(unitsQuery);
	const { items: units, canManageTopLevel } = tree;
	const navigate = useNavigate();
	const heading = useRef<HTMLHeadingElement>(null);
	const [action, setAction] = useState<UnitAction | null>(null);

	// The browser's Back leaves the unit, and the dialog about it.
	const [actionUnitId, setActionUnitId] = useState(unitId);
	if (actionUnitId !== unitId) {
		setActionUnitId(unitId);
		setAction(null);
	}

	// A link of the small screens, or a unit's action, goes away with the unit it was on, and the focus with it: it moves to the unit
	// that shows instead, which a screen reader then reads. The tree's row, which stays, keeps it.
	// The router scrolls: to the top, or with Back to where the page was.
	const shownId = useRef(unitId);
	useEffect(() => {
		if (shownId.current === unitId) return;
		shownId.current = unitId;
		if (document.activeElement === document.body) {
			heading.current?.focus({ preventScroll: true });
		}
	}, [unitId]);

	const show = (id: string | undefined) =>
		void navigate({ to: "/organization", search: { unit: id } });
	const close = () => setAction(null);
	const addTopLevel = canManageTopLevel
		? () => setAction({ kind: "create", parent: null })
		: undefined;

	return (
		<>
			{units.length === 0 ? (
				<EmptyChart onCreate={addTopLevel} />
			) : (
				<div className="lg:grid lg:h-full lg:grid-cols-[minmax(20rem,2fr)_3fr]">
					<div className="hidden overflow-auto border-e border-border bg-surf p-3 lg:block">
						{addTopLevel && <AddTopLevel onClick={addTopLevel} />}
						<TreeView
							label={m.organization_chart()}
							items={units}
							selectedId={unitId ?? null}
							onSelect={({ id }) => show(id)}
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
							<section aria-labelledby="org-chart">
								<h2
									ref={heading}
									id="org-chart"
									tabIndex={-1}
									className="mb-3 text-lg font-black text-text-col outline-none lg:sr-only"
								>
									{m.organization_chart()}
								</h2>
								<div className="lg:hidden">
									{addTopLevel && <AddTopLevel onClick={addTopLevel} />}
									<UnitLinks units={units} parentId={null} />
								</div>
								<div className="hidden lg:block">
									<EmptyState icon={Network} title={m.organization_choose()} />
								</div>
							</section>
						) : (
							<UnitDetails
								unitId={unitId}
								tree={tree}
								heading={heading}
								onAction={setAction}
							/>
						)}
					</div>
				</div>
			)}
			{action && (
				<Suspense
					fallback={
						<Modal title={actionTitle(action)} onClose={close}>
							<Skeleton className="h-40" />
						</Modal>
					}
				>
					<UnitDialog
						action={action}
						tree={tree}
						onClose={close}
						onDone={(id) => {
							close();
							if (id !== (unitId ?? null)) show(id ?? undefined);
						}}
					/>
				</Suspense>
			)}
		</>
	);
}

function AddTopLevel({ onClick }: { onClick: () => void }) {
	return (
		<Button
			v="outline"
			className="mb-3 min-h-11"
			icon={<Plus size={16} aria-hidden="true" />}
			onClick={onClick}
		>
			{m.organization_addTopLevel()}
		</Button>
	);
}

/** No unit yet: whoever can import the org chart goes to the import, whoever can create its first unit does, and the others learn who can. */
function EmptyChart({ onCreate }: { onCreate: (() => void) | undefined }) {
	const canImport = can(useSignedInUser(), permissions.organizationImport);
	return (
		<div className="p-4 sm:p-6 md:p-8">
			<EmptyState
				icon={Network}
				title={m.organization_empty()}
				description={
					canImport
						? m.organization_emptyImport()
						: onCreate
							? m.organization_emptyCreate()
							: m.organization_emptyAsk()
				}
				action={
					(canImport || onCreate) && (
						<div className="flex flex-wrap justify-center gap-2">
							{canImport && (
								<Link
									to="/organization/import"
									className="inline-flex min-h-11 items-center rounded-lg bg-accent px-3.5 text-[13px] font-semibold text-on-accent"
								>
									{m.organization_import()}
								</Link>
							)}
							{onCreate && (
								<Button
									v={canImport ? "outline" : "primary"}
									className="min-h-11"
									onClick={onCreate}
								>
									{m.organization_addFirst()}
								</Button>
							)}
						</div>
					)
				}
			/>
		</div>
	);
}
