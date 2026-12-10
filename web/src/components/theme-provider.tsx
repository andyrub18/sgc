import {
	createContext,
	type PropsWithChildren,
	use,
	useEffect,
	useState,
} from "react";
import { applyTheme, readStoredTheme, storeTheme, type Theme } from "#/theme";

type ThemeContextVal = { theme: Theme; setTheme: (val: Theme) => void };
const ThemeContext = createContext<ThemeContextVal | null>(null);

export function ThemeProvider({ children }: PropsWithChildren) {
	const [theme, setThemeState] = useState(readStoredTheme);

	// public/theme-init.js applies the stored theme before the first paint; this keeps <html> in step afterwards.
	useEffect(() => {
		applyTheme(theme);
	}, [theme]);

	function setTheme(val: Theme) {
		storeTheme(val);
		setThemeState(val);
	}

	return <ThemeContext value={{ theme, setTheme }}>{children}</ThemeContext>;
}

export function useTheme() {
	const val = use(ThemeContext);
	if (!val) throw new Error("useTheme must be used inside ThemeProvider");
	return val;
}
