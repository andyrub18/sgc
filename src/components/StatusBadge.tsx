import { m } from "#/paraglide/messages";
import type { StatusKey } from "../types";

type StatusBadgeProps = {
	status: StatusKey;
};

const sCfg: Record<StatusKey, { cls: string; dot: string }> = {
	published: { cls: "bg-green-light text-green-text", dot: "bg-green" },
	under_revision: { cls: "bg-amber-light text-amber-text", dot: "bg-amber" },
	draft: { cls: "bg-surf2 text-muted", dot: "bg-subtle" },
	archived: { cls: "bg-surf2 text-subtle", dot: "bg-border-col" },
};

const statusLabel: Record<StatusKey, () => string> = {
	published: m.status_published,
	under_revision: m.status_under_revision,
	draft: m.status_draft,
	archived: m.status_archived,
};

export default function StatusBadge({ status }: StatusBadgeProps) {
	const c = sCfg[status] ?? sCfg.draft;
	return (
		<span
			className={`inline-flex items-center gap-1.5 px-2.5 py-0.5 rounded-full text-xs font-bold whitespace-nowrap ${c.cls}`}
		>
			<span className={`w-1.5 h-1.5 rounded-full shrink-0 ${c.dot}`} />
			{statusLabel[status]?.() ?? status}
		</span>
	);
}
