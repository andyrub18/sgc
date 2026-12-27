import { useQuery } from "@tanstack/react-query";
import type { RefObject } from "react";
import Avatar from "#/components/Avatar";
import Badge from "#/components/Badge";
import ErrorNotice from "#/components/ErrorNotice";
import Skeleton from "#/components/Skeleton";
import { initials } from "#/lib/initials";
import { ancestors } from "#/lib/tree";
import { m } from "#/paraglide/messages";
import { type OrgUnitTree, type UnitPosition, unitQuery } from "./queries";
import { UnitActions } from "./UnitActions";
import { UnitLinks, UnitPath } from "./UnitLinks";
import type { UnitAction } from "./unit-actions";

type UnitDetailsProps = {
	unitId: string;
	tree: OrgUnitTree;
	heading: RefObject<HTMLHeadingElement | null>;
	onAction: (action: UnitAction) => void;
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
						<dl className="mt-3 flex flex-wrap gap-x-2 text-sm">
							<dt className="text-muted">{m.organization_head()}</dt>
							<dd className="font-semibold text-text-col">
								{unit.head?.title ?? m.organization_noHead()}
							</dd>
						</dl>
					</>
				)}
				{active && (
					<UnitActions
						key={active.id}
						unit={active}
						tree={tree}
						onAction={onAction}
					/>
				)}
			</div>

			{details.data ? (
				<Positions
					positions={details.data.positions}
					headId={details.data.head?.id}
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
	positions: readonly UnitPosition[];
	/** The position that heads the unit. */
	headId: string | undefined;
};

function Positions({ positions, headId }: PositionsProps) {
	return (
		<section aria-labelledby="org-positions">
			<h3 id="org-positions" className="mb-2 text-sm font-bold text-text-col">
				{m.organization_positions()}
			</h3>
			{positions.length === 0 ? (
				<p className="text-sm text-muted">{m.organization_noPositions()}</p>
			) : (
				<ul className="list-none divide-y divide-border rounded-xl border border-border bg-surf">
					{positions.map((position) => (
						<li
							key={position.id}
							className="grid gap-2 px-4 py-3 sm:grid-cols-2"
						>
							<div className="min-w-0">
								<p className="wrap-anywhere text-sm font-semibold text-text-col">
									{position.title}
								</p>
								<div className="mt-0.5 flex flex-wrap items-center gap-2">
									<span className="font-mono text-xs text-muted">
										{position.code}
									</span>
									{position.id === headId && (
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
									{position.holders.map(({ assignmentId, user, kind }) => (
										<li key={assignmentId} className="flex items-center gap-2">
											<span aria-hidden="true">
												<Avatar av={initials(user.displayName)} sz={28} />
											</span>
											<div className="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-1 text-sm text-text-col">
												<span className="min-w-0 wrap-anywhere">
													{user.displayName}
												</span>
												{kind === "acting" && (
													<Badge>{m.organization_acting()}</Badge>
												)}
												{user.isDeactivated && (
													<Badge tone="red">
														{m.organization_deactivated()}
													</Badge>
												)}
											</div>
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
