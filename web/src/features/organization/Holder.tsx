import Avatar from "#/components/Avatar";
import Badge from "#/components/Badge";
import Button from "#/components/Button";
import { initials } from "#/lib/initials";
import { m } from "#/paraglide/messages";
import { assignmentDates } from "./assignment-dates";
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
	/** Ends one's assignment, or withdraws it when it's upcoming, for whoever may. */
	onEnd?: (holder: PositionHolder) => void;
};

/** Holders of a position, each with the dates. */
export function Holders({ holders, upcoming = false, onEnd }: HoldersProps) {
	return (
		<ul className="list-none divide-y divide-border rounded-xl border border-border bg-surf">
			{holders.map((holder) => {
				const name = holder.user.displayName;
				return (
					<li
						key={holder.assignmentId}
						className="flex flex-wrap items-center gap-x-4 gap-y-2 px-4 py-3"
					>
						<div className="min-w-0 flex-1 basis-52">
							<Holder
								holder={holder}
								dates={assignmentDates(holder, upcoming)}
							/>
						</div>
						{onEnd && (
							<Button
								v="outline"
								className="min-h-11"
								// It starts with the button's text, for whoever says it aloud (WCAG 2.2, 2.5.3).
								aria-label={
									upcoming
										? m.organization_withdrawOf({ name })
										: m.organization_endOf({ name })
								}
								onClick={() => onEnd(holder)}
							>
								{upcoming ? m.organization_withdraw() : m.organization_end()}
							</Button>
						)}
					</li>
				);
			})}
		</ul>
	);
}
