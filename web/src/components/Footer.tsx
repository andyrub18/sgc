import { m } from "#/paraglide/messages";

export default function Footer() {
	const currentYear = new Date().getFullYear();
	return (
		<div className="h-8.5 shrink-0 border-t border-sb-border flex items-center justify-center bg-sidebar">
			<span className="text-xs text-subtle">
				{m.footer_developedBy()}{" "}
				<strong className="text-muted font-bold">Konbitek</strong>
				{` · © ${currentYear} · ${m.footer_rights()}`}
			</span>
		</div>
	);
}
