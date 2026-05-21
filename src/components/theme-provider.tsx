// app/components/theme-provider.tsx
import { useRouter } from "@tanstack/react-router";
import { createContext, type PropsWithChildren, use } from "react";
import { setThemeServerFn, type Theme } from "../theme";

type ThemeContextVal = { theme: Theme; setTheme: (val: Theme) => void };
const ThemeContext = createContext<ThemeContextVal | null>(null);

export function ThemeProvider({
	children,
	theme,
}: PropsWithChildren<{ theme: Theme }>) {
	const router = useRouter();

	function setTheme(val: Theme) {
		// Update cookie on server, then invalidate to re-render with new theme
		setThemeServerFn({ data: val }).then(() => router.invalidate());
	}

	return <ThemeContext value={{ theme, setTheme }}>{children}</ThemeContext>;
}

export function useTheme() {
	const val = use(ThemeContext);
	if (!val) throw new Error("useTheme must be used inside ThemeProvider");
	return val;
}
