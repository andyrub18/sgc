import type { RoleKey } from "../types";

type RoleBadgeProps = {
	role: RoleKey;
};

const rCfg: Record<RoleKey, { cls: string }> = {
	Admin: { cls: "bg-violet-light text-violet-text" },
	Éditeur: { cls: "bg-accent-light text-accent-text" },
	Lecteur: { cls: "bg-green-light text-green-text" },
};

export default function RoleBadge({ role }: RoleBadgeProps) {
	const c = (rCfg as Record<string, { cls: string }>)[role] ?? {
		cls: "bg-surf2 text-muted",
	};
	return (
		<span
			className={`px-2.5 py-0.5 rounded-lg text-xs font-bold whitespace-nowrap ${c.cls}`}
		>
			{role}
		</span>
	);
}
