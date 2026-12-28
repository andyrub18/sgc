import { useSuspenseQuery } from "@tanstack/react-query";
import { Link, useNavigate } from "@tanstack/react-router";
import { Network, Plus, Upload } from "lucide-react";
import { lazy, Suspense, useRef, useState } from "react";
import { flushSync } from "react-dom";
import Button from "#/components/Button";
import EmptyState from "#/components/EmptyState";
import Modal from "#/components/Modal";
import Skeleton from "#/components/Skeleton";
import TreeView from "#/components/TreeView";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { m } from "#/paraglide/messages";
import { actionTitle, type OrgAction, type Place } from "./actions";
import { PositionDetails } from "./PositionDetails";
import { unitsQuery } from "./queries";
import { UnitDetails } from "./UnitDetails";
import { UnitLinks, VacantCount } from "./UnitLinks";

const OrgDialog = lazy(() => import("./OrgDialog"));

/**
 * The org chart. From 1024 px, the tree and the selected unit side by side, each scrolling on its own. On a smaller screen, one unit at a time,
 * with links to its sub-units and to the units above it. A position opened from its unit takes the unit's place.
 * The address holds what shows (`place`), so the browser's Back goes back to what showed before.
 */
export function OrgChart({ place }: { place: Place }) {
	const { unit: unitId, position: positionId } = place;
	const { data: tree } = useSuspenseQuery(unitsQuery);
	const { items: units, canManageTopLevel } = tree;
	const navigate = useNavigate();
	const [action, setAction] = useState<OrgAction | null>(null);

	// Each move from a unit or a position to another leaves the dialog about the one before, as with the browser's Back.
	// The unit of a position isn't a move: the address corrects it when the position is elsewhere.
	const shown = positionId ?? unitId;
	const [view, setView] = useState({ shown, move: 0 });
	if (view.shown !== shown) {
		setView({ shown, move: view.move + 1 });
		setAction(null);
	}

	// A link of the page, or a button, goes away with what it was on, and the focus with it: it moves to the title of what shows instead,
	// which a screen reader then reads. The tree's row, which stays, keeps it. A position has its title once it's loaded.
	// The router scrolls: to the top, or with Back to where the page was.
	const titleRef = useRef<HTMLHeadingElement | null>(null);
	const focusedMove = useRef(0);
	const heading = (title: HTMLHeadingElement | null) => {
		titleRef.current = title;
		if (title === null || focusedMove.current === view.move) return;
		focusedMove.current = view.move;
		if (document.activeElement === document.body) {
			title.focus({ preventScroll: true });
		}
	};

	const show = (next: Place) =>
		void navigate({ to: "/organization", search: next });
	const focusTitle = () => titleRef.current?.focus({ preventScroll: true });
	const close = () => {
		// The dialog gives the focus back to the button that opened it, unless it's gone: someone else has just ended that assignment, say.
		flushSync(() => setAction(null));
		if (document.activeElement === document.body) focusTitle();
	};
	const done = (next?: Place) => {
		close();
		if (next) show(next);
		// The button goes away with the assignment it was on, now or once the page has loaded again.
		else if (action && "holder" in action) focusTitle();
	};
	const addTopLevel = canManageTopLevel
		? () => setAction({ kind: "createUnit", parent: null })
		: undefined;

	return (
		<>
			{units.length === 0 ? (
				<EmptyChart onCreate={addTopLevel} />
			) : (
				<div className="lg:grid lg:h-full lg:grid-cols-[minmax(20rem,2fr)_3fr]">
					<div className="hidden overflow-auto border-e border-border bg-surf p-3 lg:block">
						<ChartActions onCreate={addTopLevel} />
						<TreeView
							label={m.organization_chart()}
							items={units}
							selectedId={unitId ?? null}
							onSelect={({ id }) => show({ unit: id })}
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
					{/* The router scrolls it back to the top for another unit or position (`router.tsx`). */}
					<div id="org-unit" className="p-4 sm:p-6 lg:overflow-auto">
						{positionId !== undefined ? (
							<PositionDetails
								key={positionId}
								positionId={positionId}
								unitId={unitId}
								tree={tree}
								heading={heading}
								onAction={setAction}
							/>
						) : unitId === undefined ? (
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
									<ChartActions onCreate={addTopLevel} />
									<UnitLinks units={units} parentId={null} />
								</div>
								<div className="hidden lg:block">
									<EmptyState icon={Network} title={m.organization_choose()} />
								</div>
							</section>
						) : (
							<UnitDetails
								key={unitId}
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
					<OrgDialog
						action={action}
						tree={tree}
						onClose={close}
						onDone={done}
					/>
				</Suspense>
			)}
		</>
	);
}

/** What changes the whole chart: a new top-level unit, and the import, for whoever may. */
function ChartActions({ onCreate }: { onCreate: (() => void) | undefined }) {
	const canImport = can(useSignedInUser(), permissions.organizationImport);
	if (!onCreate && !canImport) return null;
	return (
		<div className="mb-3 flex flex-wrap gap-2">
			{onCreate && (
				<Button
					v="outline"
					className="min-h-11"
					icon={<Plus size={16} aria-hidden="true" />}
					onClick={onCreate}
				>
					{m.organization_addTopLevel()}
				</Button>
			)}
			{canImport && (
				<Link
					to="/organization/import"
					className="inline-flex min-h-11 items-center gap-1 rounded-lg border border-border px-3.5 text-[13px] font-semibold text-text-col"
				>
					<Upload size={16} aria-hidden="true" />
					{m.organization_import()}
				</Link>
			)}
		</div>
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
