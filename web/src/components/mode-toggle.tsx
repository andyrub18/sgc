import { Moon, Sun } from "lucide-react";
import { useTheme } from "#/components/theme-provider";
import { m } from "#/paraglide/messages";
import type { Theme } from "#/theme";

type ModeToggleProps = {
	/** What choosing a theme does: by default, it applies and this browser keeps it. The shell saves it to the user first. */
	onSelect?: (theme: Theme) => void;
	disabled?: boolean;
};

export function ModeToggle({ onSelect, disabled = false }: ModeToggleProps) {
	const { theme, setTheme } = useTheme();
	const next: Theme = theme === "light" ? "dark" : "light";

	return (
		<button
			type="button"
			onClick={() => (onSelect ?? setTheme)(next)}
			disabled={disabled}
			className="h-8 px-2.5 rounded-md border flex items-center gap-1 text-xs font-extrabold transition-colors cursor-pointer disabled:opacity-60 disabled:cursor-wait border-[#DDE3F0] dark:border-[#172033] text-[#5A6B8A] dark:text-[#6B85AA] hover:border-blue-600 dark:hover:border-blue-400"
			aria-label={
				next === "dark" ? m.theme_switchToDark() : m.theme_switchToLight()
			}
		>
			<Sun className="h-3.5 w-3.5 dark:hidden" />
			<Moon className="h-3.5 w-3.5 hidden dark:block" />
		</button>
	);
}
