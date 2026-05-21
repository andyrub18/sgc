// app/components/mode-toggle.tsx
import { Moon, Sun } from "lucide-react";
import { useTheme } from "@/components/theme-provider";

export function ModeToggle() {
	const { theme, setTheme } = useTheme();

	return (
		<button
			type="button"
			onClick={() => setTheme(theme === "light" ? "dark" : "light")}
			className="rounded-md border p-2 hover:bg-gray-100 dark:hover:bg-gray-800 transition-colors"
			aria-label="Toggle theme"
		>
			<Sun className="h-5 w-5 dark:hidden" />
			<Moon className="h-5 w-5 hidden dark:block" />
		</button>
	);
}
