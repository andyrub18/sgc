import Avatar from "#/components/Avatar";
import Badge from "#/components/Badge";
import { formatDateTime } from "#/lib/format";
import { initials } from "#/lib/initials";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import type { PositionHolder } from "./queries";

type HolderProps = {
	holder: PositionHolder;
	/** From when to when they hold the position. */
	dates?: string;
};

/** Someone who holds a position, held it or will: their name, and what to know about them. */
export function Holder({ holder: { user, kind }, dates }: HolderProps) {
	return (
		<div className="flex items-center gap-2">
			{/* The initials repeat the name. */}
			<span aria-hidden="true">
				<Avatar av={initials(user.displayName)} sz={28} />
			</span>
			<div className="min-w-0">
				<div className="flex flex-wrap items-center gap-x-2 gap-y-1 text-sm text-text-col">
					<span className="min-w-0 wrap-anywhere">{user.displayName}</span>
					{kind === "acting" && <Badge>{m.organization_acting()}</Badge>}
					{user.isDeactivated && (
						<Badge tone="red">{m.organization_deactivated()}</Badge>
					)}
				</div>
				{dates !== undefined && (
					<p className="mt-0.5 text-xs text-muted">{dates}</p>
				)}
			</div>
		</div>
	);
}

type HoldersProps = {
	holders: readonly PositionHolder[];
	/** They don't hold it yet. */
	upcoming?: boolean;
};

/** Holders of a position, each with the dates. */
export function Holders({ holders, upcoming = false }: HoldersProps) {
	const at = (iso: string) => formatDateTime(iso, getLocale(), "short");
	return (
		<ul className="list-none divide-y divide-border rounded-xl border border-border bg-surf">
			{holders.map((holder) => {
				const start = at(holder.startsAt);
				return (
					<li key={holder.assignmentId} className="px-4 py-3">
						<Holder
							holder={holder}
							dates={
								holder.endsAt !== null
									? m.organization_period({ start, end: at(holder.endsAt) })
									: upcoming
										? m.organization_from({ start })
										: m.organization_since({ start })
							}
						/>
					</li>
				);
			})}
		</ul>
	);
}
