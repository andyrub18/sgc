import { AlertCircle, CheckCircle, Info, X } from "lucide-react";
import { m } from "#/paraglide/messages";
import type { ToastItem } from "#/types";

const ICONS = {
	success: <CheckCircle size={15} />,
	error: <AlertCircle size={15} />,
	info: <Info size={15} />,
};

const COLORS = {
	success: "text-green-text",
	error: "text-red-text",
	info: "text-accent-text",
};

type ToastProps = {
	toasts: ToastItem[];
	remove?: (id: number) => void;
};

export default function Toast({ toasts, remove }: ToastProps) {
	if (!toasts.length) return null;
	return (
		<div
			role="status"
			aria-live="polite"
			aria-atomic="false"
			className="fixed bottom-4 left-4 right-4 sm:left-auto sm:right-4 sm:w-auto z-9999 flex flex-col gap-2 items-stretch sm:items-end"
		>
			{toasts.map((t) => (
				<div
					key={t.id}
					className={[
						"flex items-center gap-2 bg-surf border border-border rounded-xl",
						"px-4 py-3 text-sm font-semibold shadow-lg",
						COLORS[t.type] || COLORS.success,
					].join(" ")}
				>
					{ICONS[t.type] || ICONS.success}
					<span className="flex-1">{t.msg}</span>
					<button
						type="button"
						onClick={() => remove?.(t.id)}
						aria-label={m.c_close()}
						className="ml-1 shrink-0 opacity-60 hover:opacity-100 text-current"
					>
						<X size={14} />
					</button>
				</div>
			))}
		</div>
	);
}
