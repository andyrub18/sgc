import { Globe } from "lucide-react";
import { m } from "#/paraglide/messages";
import {
	getLocale,
	type Locale,
	locales,
	setLocale,
} from "#/paraglide/runtime";
import { toolbarButton } from "./toolbar";

type LanguageSwitcherProps = {
	className?: string;
	/** What choosing a language does: by default, the page loads again in it. The shell saves it to the user first. */
	onSelect?: (locale: Locale) => void;
	disabled?: boolean;
};

export function LanguageSwitcher({
	className,
	onSelect = (locale) => setLocale(locale),
	disabled = false,
}: LanguageSwitcherProps) {
	const current = getLocale();
	const langNext = locales[(locales.indexOf(current) + 1) % locales.length];

	return (
		<div className={className ?? "flex gap-1.5"}>
			<button
				type="button"
				aria-label={m.login_changeLanguage({ lang: langNext.toUpperCase() })}
				onClick={() => onSelect(langNext)}
				disabled={disabled}
				className={toolbarButton}
			>
				<Globe size={12} />
				{current.toUpperCase()}
			</button>
		</div>
	);
}
