import { useQuery } from "@tanstack/react-query";
import { Link, Navigate } from "@tanstack/react-router";
import { Archive, ChevronRight, Pencil, UserPlus } from "lucide-react";
import { lazy, type RefCallback, Suspense } from "react";
import Badge from "#/components/Badge";
import Button from "#/components/Button";
import Disclosure from "#/components/Disclosure";
import ErrorNotice from "#/components/ErrorNotice";
import Skeleton from "#/components/Skeleton";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { formatNumber } from "#/lib/format";
import { ancestors } from "#/lib/tree";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import type { OrgAction } from "./actions";
import { Holders } from "./Holder";
import { type OrgPosition, type OrgUnitTree, positionQuery } from "./queries";
import { UnitPath } from "./UnitLinks";

const PositionRoles = lazy(() => import("./PositionRoles"));

type PositionDetailsProps = {
	positionId: string;
	/** The unit in the address. */
	unitId: string | undefined;
	tree: OrgUnitTree;
	heading: RefCallback<HTMLHeadingElement>;
	onAction: (action: OrgAction) => void;
};

/** A position, in its unit's place: the position it reports to, those who hold it, held it or will, its roles, and the positions that report to it. */
export function PositionDetails({
	positionId,
	unitId,
	tree,
	heading,
	onAction,
}: PositionDetailsProps) {
	const {
		data: position,
		error,
		refetch,
	} = useQuery(positionQuery(positionId));
	const canReadRoles = can(useSignedInUser(), permissions.rolesRead);
	const units = tree.items;
	// Until the position says it, its unit is the one in the address.
	const unit = units.find(({ id }) => id === (position?.unit.id ?? unitId));

	return (
		<div className="grid gap-6">
			<div>
				<div className="mb-2 lg:hidden">
					<UnitPath above={unit ? [...ancestors(units, unit.id), unit] : []} />
				</div>
				{position ? (
					<>
						{position.unit.id !== unitId && (
							// It moved, or the link names no unit: the tree then shows where it is.
							<Navigate
								to="/organization"
								search={{ unit: position.unit.id, position: positionId }}
								replace
							/>
						)}
						<Summary position={position} heading={heading} />
						{unit?.canManageStructure && position.status === "active" && (
							<div className="mt-4 flex flex-wrap gap-2">
								<Button
									v="outline"
									className="min-h-11"
									icon={<Pencil size={16} aria-hidden="true" />}
									onClick={() => onAction({ kind: "editPosition", position })}
								>
									{m.c_edit()}
								</Button>
								<Button
									v="outline"
									className="min-h-11"
									icon={<Archive size={16} aria-hidden="true" />}
									onClick={() =>
										onAction({ kind: "archivePosition", position })
									}
								>
									{m.c_archive()}
								</Button>
							</div>
						)}
					</>
				) : error ? (
					<ErrorNotice error={error} onRetry={() => void refetch()} />
				) : (
					<div className="grid gap-2" aria-hidden="true">
						<Skeleton className="h-8" />
						<Skeleton className="h-24" />
						<Skeleton className="h-16" />
					</div>
				)}
			</div>
			{position && (
				<PositionHolders
					position={position}
					onAction={unit?.canManageAssignments ? onAction : undefined}
				/>
			)}
			{/* An archived position has no holder, so its roles give nothing. */}
			{position?.status === "active" && canReadRoles && (
				<Suspense fallback={<Skeleton className="h-24" />}>
					<PositionRoles positionId={positionId} />
				</Suspense>
			)}
			{position && position.reports.length > 0 && (
				<Reports reports={position.reports} />
			)}
		</div>
	);
}

const link =
	"inline-flex min-h-11 items-center wrap-anywhere rounded-lg font-semibold text-accent-text hover:underline focus-visible:outline-2 focus-visible:outline-accent-text";

type SummaryProps = {
	position: OrgPosition;
	heading: RefCallback<HTMLHeadingElement>;
};

function Summary({ position, heading }: SummaryProps) {
	const { unit, reportsTo } = position;
	return (
		<>
			<div className="flex flex-wrap items-center gap-x-3 gap-y-1">
				<h2
					ref={heading}
					tabIndex={-1}
					className="min-w-0 wrap-anywhere text-xl font-black tracking-tight text-text-col outline-none"
				>
					{position.title}
				</h2>
				{position.isHead && <Badge>{m.organization_head()}</Badge>}
				{position.status === "archived" && (
					<Badge>{m.organization_positionArchived()}</Badge>
				)}
			</div>
			<p className="mt-1 font-mono text-sm text-muted">{position.code}</p>
			<dl className="mt-2 grid grid-cols-[auto_1fr] items-baseline gap-x-3 text-sm">
				<dt className="text-muted">{m.organization_unit()}</dt>
				<dd className="min-w-0">
					<Link to="/organization" search={{ unit: unit.id }} className={link}>
						{unit.name}
					</Link>
				</dd>
				<dt className="text-muted">{m.organization_reportsTo()}</dt>
				<dd className="flex min-w-0 flex-wrap items-baseline gap-x-2">
					{reportsTo ? (
						<>
							<Link
								to="/organization"
								search={{ unit: reportsTo.unit.id, position: reportsTo.id }}
								className={link}
							>
								{reportsTo.title}
							</Link>
							<span className="wrap-anywhere text-muted">
								{reportsTo.unit.name}
							</span>
						</>
					) : (
						<span className="inline-flex min-h-11 items-center font-semibold text-text-col">
							{m.organization_none()}
						</span>
					)}
				</dd>
			</dl>
		</>
	);
}

const sectionTitle = "mb-2 text-sm font-bold text-text-col";

type PositionHoldersProps = {
	position: OrgPosition;
	/** Assigns someone, or ends an assignment, for whoever may. */
	onAction: ((action: OrgAction) => void) | undefined;
};

function PositionHolders({ position, onAction }: PositionHoldersProps) {
	const { current, future, past } = position;
	return (
		<>
			{/* Nobody can hold an archived position. */}
			{position.status === "active" && (
				<section aria-labelledby="org-holders">
					<div className="mb-2 flex flex-wrap items-center justify-between gap-2">
						<h3 id="org-holders" className="text-sm font-bold text-text-col">
							{m.organization_holders()}
						</h3>
						{onAction && (
							<Button
								v="outline"
								className="min-h-11"
								icon={<UserPlus size={16} aria-hidden="true" />}
								onClick={() => onAction({ kind: "assign", position })}
							>
								{m.organization_assign()}
							</Button>
						)}
					</div>
					{current.length > 0 ? (
						<Holders
							holders={current}
							onEnd={
								onAction &&
								((holder) => onAction({ kind: "endAssignment", holder }))
							}
						/>
					) : (
						<Badge tone="amber">{m.organization_vacant()}</Badge>
					)}
				</section>
			)}
			{future.length > 0 && (
				<section aria-labelledby="org-upcoming">
					<h3 id="org-upcoming" className={sectionTitle}>
						{m.organization_upcoming()}
					</h3>
					<Holders
						holders={future}
						upcoming
						onEnd={
							onAction &&
							((holder) => onAction({ kind: "withdrawAssignment", holder }))
						}
					/>
				</section>
			)}
			{past.length > 0 && (
				<Disclosure
					summary={m.organization_past({
						count: formatNumber(past.length, getLocale()),
					})}
				>
					<Holders holders={past} />
				</Disclosure>
			)}
		</>
	);
}

function Reports({ reports }: Pick<OrgPosition, "reports">) {
	return (
		<section aria-labelledby="org-reports">
			<h3 id="org-reports" className={sectionTitle}>
				{m.organization_reports()}
			</h3>
			<ul className="list-none divide-y divide-border rounded-xl border border-border bg-surf">
				{reports.map(({ id, title, unit }) => (
					<li key={id}>
						<Link
							to="/organization"
							search={{ unit: unit.id, position: id }}
							className="flex min-h-11 items-center gap-2 rounded-lg px-4 py-2.5 text-sm text-text-col hover:bg-surf2 focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-accent-text"
						>
							<span className="grid min-w-0 flex-1 wrap-anywhere">
								<span className="font-semibold">{title}</span>
								<span className="text-xs">{unit.name}</span>
							</span>
							<ChevronRight
								size={16}
								aria-hidden="true"
								className="shrink-0 text-muted"
							/>
						</Link>
					</li>
				))}
			</ul>
		</section>
	);
}
