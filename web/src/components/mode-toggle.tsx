import { Moon, Sun } from "lucide-react";
import { useTheme } from "#/components/theme-provider";
import { m } from "#/paraglide/messages";
import type { Theme } from "#/theme";
import { toolbarButton } from "./toolbar";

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
			className={toolbarButton}
			aria-label={
				next === "dark" ? m.theme_switchToDark() : m.theme_switchToLight()
			}
		>
			<Sun className="h-3.5 w-3.5 dark:hidden" />
			<Moon className="h-3.5 w-3.5 hidden dark:block" />
		</button>
	);
}
