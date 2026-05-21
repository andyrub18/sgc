// app/components/LanguageSwitcher.tsx

import { Globe } from "lucide-react";
import { m } from "#/paraglide/messages";
import { getLocale, locales, setLocale } from "../paraglide/runtime.js";

type LanguageSwitcherProps = {
	className?: string;
};

export function LanguageSwitcher({ className }: LanguageSwitcherProps) {
	const current = getLocale();
	const langNext = locales[(locales.indexOf(current) + 1) % locales.length];

	return (
		<div className={className ?? "flex gap-1.5"}>
			<button
				type="button"
				aria-label={m.login_changeLanguage({ lang: langNext.toUpperCase() })}
				onClick={() => setLocale(langNext)}
				className="h-8 px-2.5 rounded-md border flex items-center gap-1 text-xs font-extrabold transition-colors cursor-pointer border-[#DDE3F0] dark:border-[#172033] text-[#5A6B8A] dark:text-[#6B85AA] hover:border-blue-600 dark:hover:border-blue-400"
			>
				<Globe size={12} />
				{current.toUpperCase()}
			</button>
		</div>
	);
}
