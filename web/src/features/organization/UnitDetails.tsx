import { useQuery } from "@tanstack/react-query";
import { Link } from "@tanstack/react-router";
import { Plus } from "lucide-react";
import type { RefCallback } from "react";
import Badge from "#/components/Badge";
import Button from "#/components/Button";
import ErrorNotice from "#/components/ErrorNotice";
import Skeleton from "#/components/Skeleton";
import { ancestors } from "#/lib/tree";
import { m } from "#/paraglide/messages";
import type { OrgAction } from "./actions";
import { Holder } from "./Holder";
import { type OrgUnitDetails, type OrgUnitTree, unitQuery } from "./queries";
import { UnitActions } from "./UnitActions";
import { UnitLinks, UnitPath } from "./UnitLinks";

type UnitDetailsProps = {
	unitId: string;
	tree: OrgUnitTree;
	heading: RefCallback<HTMLHeadingElement>;
	onAction: (action: OrgAction) => void;
};

/**
 * A unit: its head, then its positions with those who hold them now. What the chart knows of it shows at once, before its positions load.
 * A unit that isn't in the chart is archived, which an old link can still lead to, or doesn't exist.
 */
export function UnitDetails({
	unitId,
	tree,
	heading,
	onAction,
}: UnitDetailsProps) {
	const details = useQuery(unitQuery(unitId));
	const units = tree.items;
	const active = units.find(({ id }) => id === unitId);
	const unit = active ?? details.data;
	const parent = units.find(({ id }) => id === unit?.parentId);
	const hasSubUnits = units.some(({ parentId }) => parentId === unitId);
	const managed = active?.canManageStructure ? active : undefined;

	return (
		<div className="grid gap-6">
			<div>
				<div className="mb-2 lg:hidden">
					<UnitPath
						above={parent ? [...ancestors(units, parent.id), parent] : []}
					/>
				</div>
				{unit && (
					<>
						<div className="flex flex-wrap items-center gap-x-3 gap-y-1">
							<h2
								ref={heading}
								tabIndex={-1}
								className="min-w-0 wrap-anywhere text-xl font-black tracking-tight text-text-col outline-none"
							>
								{unit.name}
							</h2>
							{unit.status === "archived" && (
								<Badge>{m.organization_archived()}</Badge>
							)}
						</div>
						<p className="mt-1 text-sm text-muted">
							{unit.type} · <span className="font-mono">{unit.code}</span>
						</p>
						<div className="mt-1 flex min-h-11 flex-wrap items-center gap-x-4 text-sm">
							<dl className="flex flex-wrap gap-x-2">
								<dt className="text-muted">{m.organization_head()}</dt>
								<dd className="min-w-0 wrap-anywhere font-semibold text-text-col">
									{unit.head?.title ?? m.organization_none()}
								</dd>
							</dl>
							{/* The dialog lists the unit's positions: there are some, and they're here. */}
							{managed && details.data && details.data.positions.length > 0 && (
								<button
									type="button"
									onClick={() =>
										onAction({ kind: "chooseHead", unit: managed })
									}
									className="min-h-11 cursor-pointer rounded-lg font-semibold text-accent-text hover:underline focus-visible:outline-2 focus-visible:outline-accent-text"
								>
									{m.organization_chooseHead()}
								</button>
							)}
						</div>
					</>
				)}
				{active && (
					<UnitActions unit={active} tree={tree} onAction={onAction} />
				)}
			</div>

			{details.data ? (
				<Positions
					unit={details.data}
					onAdd={
						managed &&
						(() => onAction({ kind: "createPosition", unit: managed }))
					}
				/>
			) : details.isError ? (
				<ErrorNotice
					error={details.error}
					onRetry={() => void details.refetch()}
				/>
			) : (
				<div className="grid gap-2" aria-hidden="true">
					{[0, 1, 2].map((row) => (
						<Skeleton key={row} className="h-16" />
					))}
				</div>
			)}

			{hasSubUnits && (
				<section aria-labelledby="org-sub-units" className="lg:hidden">
					<h3
						id="org-sub-units"
						className="mb-2 text-sm font-bold text-text-col"
					>
						{m.organization_subUnits()}
					</h3>
					<UnitLinks units={units} parentId={unitId} />
				</section>
			)}
		</div>
	);
}

type PositionsProps = {
	unit: OrgUnitDetails;
	/** Adds a position, for whoever may. */
	onAdd: (() => void) | undefined;
};

function Positions({ unit: { id, head, positions }, onAdd }: PositionsProps) {
	return (
		<section aria-labelledby="org-positions">
			<div className="mb-2 flex flex-wrap items-center justify-between gap-2">
				<h3 id="org-positions" className="text-sm font-bold text-text-col">
					{m.organization_positions()}
				</h3>
				{onAdd && (
					<Button
						v="outline"
						className="min-h-11"
						icon={<Plus size={16} aria-hidden="true" />}
						onClick={onAdd}
					>
						{m.organization_addPosition()}
					</Button>
				)}
			</div>
			{positions.length === 0 ? (
				<p className="text-sm text-muted">{m.organization_noPositions()}</p>
			) : (
				<ul className="list-none divide-y divide-border rounded-xl border border-border bg-surf">
					{positions.map((position) => (
						<li
							key={position.id}
							className="relative grid gap-2 px-4 py-3 sm:grid-cols-2"
						>
							<div className="min-w-0">
								{/* The link covers the row: a target large enough for a finger. */}
								<Link
									to="/organization"
									search={{ unit: id, position: position.id }}
									className="wrap-anywhere text-sm font-semibold text-accent-text outline-none after:absolute after:inset-0 after:rounded-xl hover:underline focus-visible:after:outline-2 focus-visible:after:-outline-offset-2 focus-visible:after:outline-accent-text"
								>
									{position.title}
								</Link>
								<div className="mt-0.5 flex flex-wrap items-center gap-2">
									<span className="font-mono text-xs text-muted">
										{position.code}
									</span>
									{position.id === head?.id && (
										<Badge>{m.organization_head()}</Badge>
									)}
								</div>
							</div>
							{position.holders.length === 0 ? (
								<div>
									<Badge tone="amber">{m.organization_vacant()}</Badge>
								</div>
							) : (
								<ul className="grid min-w-0 list-none gap-2">
									{position.holders.map((holder) => (
										<li key={holder.assignmentId}>
											<Holder holder={holder} />
										</li>
									))}
								</ul>
							)}
						</li>
					))}
				</ul>
			)}
		</section>
	);
}
