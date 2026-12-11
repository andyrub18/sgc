import type { ComponentType, ReactNode } from "react";

type EmptyStateProps = {
	icon?: ComponentType<{
		size?: number;
		className?: string;
		"aria-hidden"?: boolean | "true" | "false";
	}>;
	title: string;
	description?: string;
	action?: ReactNode;
};

export default function EmptyState({
	icon: Icon,
	title,
	description,
	action,
}: EmptyStateProps) {
	return (
		<div className="flex flex-col items-center justify-center gap-3 py-12 text-center">
			{Icon && <Icon size={32} className="text-subtle" aria-hidden="true" />}
			<p className="font-extrabold text-sm text-text-col">{title}</p>
			{description && (
				<p className="text-xs text-muted max-w-60">{description}</p>
			)}
			{action && <div className="mt-1">{action}</div>}
		</div>
	);
}
