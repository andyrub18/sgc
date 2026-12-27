import { Link } from "@tanstack/react-router";
import { ChevronRight } from "lucide-react";
import Badge from "#/components/Badge";
import { formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import type { OrgUnit } from "./queries";

const link =
	"rounded-lg focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-accent-text";

/** How many of the unit's own positions are vacant, if any. */
export function VacantCount({ unit }: { unit: OrgUnit }) {
	return unit.vacantPositionCount > 0 ? (
		<Badge tone="amber">
			{m.organization_vacantCount({
				count: formatNumber(unit.vacantPositionCount, getLocale()),
			})}
		</Badge>
	) : null;
}

type UnitLinksProps = {
	units: readonly OrgUnit[];
	/** The unit whose sub-units to list, or `null` for the top-level ones. */
	parentId: string | null;
};

/** One level of the org chart, on a small screen: a link to each unit. */
export function UnitLinks({ units, parentId }: UnitLinksProps) {
	return (
		<ul className="list-none divide-y divide-border rounded-xl border border-border bg-surf">
			{units
				.filter((unit) => unit.parentId === parentId)
				.map((unit) => (
					<li key={unit.id}>
						<Link
							to="/organization"
							search={{ unit: unit.id }}
							className={`flex min-h-11 items-center gap-2 px-4 py-2.5 text-sm font-semibold text-text-col hover:bg-surf2 ${link}`}
						>
							<span className="min-w-0 flex-1 wrap-anywhere">{unit.name}</span>
							<VacantCount unit={unit} />
							<ChevronRight
								size={16}
								aria-hidden="true"
								className="shrink-0 text-muted"
							/>
						</Link>
					</li>
				))}
		</ul>
	);
}

/** The units above what shows, from the whole chart down, on a small screen: a link to each. */
export function UnitPath({ above }: { above: readonly OrgUnit[] }) {
	const item = `inline-flex min-h-11 min-w-0 items-center px-1 wrap-anywhere font-semibold text-accent-text hover:underline ${link}`;
	return (
		<nav aria-label={m.organization_path()} className="text-sm">
			<ol className="flex list-none flex-wrap items-center">
				<li>
					<Link to="/organization" className={item}>
						{m.organization_chart()}
					</Link>
				</li>
				{above.map((unit) => (
					<li key={unit.id} className="flex min-w-0 items-center">
						<ChevronRight
							size={14}
							aria-hidden="true"
							className="shrink-0 text-muted"
						/>
						<Link
							to="/organization"
							search={{ unit: unit.id }}
							className={item}
						>
							{unit.name}
						</Link>
					</li>
				))}
			</ol>
		</nav>
	);
}
