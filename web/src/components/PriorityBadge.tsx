import type { PriorityKey } from "../types";

type PriorityBadgeProps = {
	priority: PriorityKey;
};

const pCfg: Record<PriorityKey, { cls: string }> = {
	Urgente: { cls: "bg-red-light text-red-text" },
	Haute: { cls: "bg-amber-light text-amber-text" },
	Normale: { cls: "bg-accent-light text-accent-text" },
};

export default function PriorityBadge({ priority }: PriorityBadgeProps) {
	const c = (pCfg as Record<string, { cls: string }>)[priority] ?? pCfg.Normale;
	return (
		<span
			className={`px-2.5 py-0.5 rounded-lg text-xs font-bold whitespace-nowrap ${c.cls}`}
		>
			{priority}
		</span>
	);
}
