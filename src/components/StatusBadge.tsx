import type { StatusKey } from "../types";

type StatusBadgeProps = {
	status: StatusKey;
};

const sCfg: Record<StatusKey, { cls: string; dot: string }> = {
	Publié: { cls: "bg-green-light text-green-text", dot: "bg-green" },
	"En révision": { cls: "bg-amber-light text-amber-text", dot: "bg-amber" },
	Brouillon: { cls: "bg-surf2 text-muted", dot: "bg-subtle" },
	Archivé: { cls: "bg-surf2 text-subtle", dot: "bg-border-col" },
};

export default function StatusBadge({ status }: StatusBadgeProps) {
	const c =
		(sCfg as Record<string, { cls: string; dot: string }>)[status] ??
		sCfg.Brouillon;
	return (
		<span
			className={`inline-flex items-center gap-1.5 px-2.5 py-0.5 rounded-full text-xs font-bold whitespace-nowrap ${c.cls}`}
		>
			<span className={`w-1.5 h-1.5 rounded-full shrink-0 ${c.dot}`} />
			{status}
		</span>
	);
}
