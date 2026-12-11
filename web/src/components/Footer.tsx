import { m } from "#/paraglide/messages";

// A name, the same in every language.
const company = "Konbitèk";

export default function Footer() {
	// A year, not a number: no thousands separator ("2 026" in French).
	const year = String(new Date().getFullYear());
	return (
		<div className="h-8.5 shrink-0 border-t border-sb-border flex items-center justify-center bg-sidebar">
			<span className="text-xs text-subtle">
				{m.footer_credit({ company, year })}
			</span>
		</div>
	);
}
