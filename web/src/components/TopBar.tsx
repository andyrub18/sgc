import { useLocation } from "@tanstack/react-router";
import { BookOpen, Menu } from "lucide-react";
import { errorMessage } from "#/api/error-messages";
import { useUpdatePreferences } from "#/features/session/queries";
import { assignLocation } from "#/lib/navigate";
import { m } from "#/paraglide/messages";
import { localizeUrl } from "#/paraglide/runtime";
import { LanguageSwitcher } from "./language-switcher";
import { ModeToggle } from "./mode-toggle";
import Toast from "./Toast";

type TopBarProps = {
	onMenuOpen: () => void;
	onTourOpen: () => void;
};

const PAGE_TITLES: Record<string, () => string> = {
	"/dashboard": m.nav_dashboard,
	"/audit": m.nav_audit,
	"/settings": m.nav_settings,
};

function usePageTitle(): string {
	const pathname = useLocation({ select: (location) => location.pathname });
	const match = Object.keys(PAGE_TITLES).find(
		(key) => pathname === key || pathname.startsWith(`${key}/`),
	);
	return match ? PAGE_TITLES[match]() : "";
}

export default function TopBar({ onMenuOpen, onTourOpen }: TopBarProps) {
	const title = usePageTitle();
	// The language and theme the user picks are saved first, so they follow the user to other devices (D3).
	// A choice that couldn't be saved doesn't apply.
	const preferences = useUpdatePreferences();

	return (
		<header className="h-13 shrink-0 border-b border-sb-border bg-sidebar flex items-center px-4 gap-3">
			{/* Mobile menu */}
			<button
				type="button"
				onClick={onMenuOpen}
				aria-label={m.nav_openMenu()}
				className="md:hidden w-11 h-11 -ml-2 shrink-0 rounded-lg flex items-center justify-center text-muted hover:bg-surf2 focus-visible:outline-2 focus-visible:outline-accent"
			>
				<Menu size={18} />
			</button>

			{/* Page title */}
			<h1 className="flex-1 text-sm font-bold text-text-col truncate">
				{title}
			</h1>

			{/* Controls */}
			<div className="flex items-center gap-1.5">
				<button
					type="button"
					onClick={onTourOpen}
					title={m.tour_start()}
					aria-label={m.tour_start()}
					className="h-8 px-2.5 rounded-md border flex items-center gap-1 text-xs font-extrabold transition-colors cursor-pointer border-[#DDE3F0] dark:border-[#172033] text-[#5A6B8A] dark:text-[#6B85AA] hover:border-blue-600 dark:hover:border-blue-400"
				>
					<BookOpen size={12} />
				</button>
				<LanguageSwitcher
					disabled={preferences.isPending}
					onSelect={(locale) =>
						preferences.mutate(
							{ locale },
							{
								// The page loads again in the saved language.
								onSuccess: () =>
									assignLocation(
										localizeUrl(window.location.href, { locale }).href,
									),
							},
						)
					}
				/>
				{/* Once saved, the shell shows the user's theme (useSavedTheme). */}
				<ModeToggle
					disabled={preferences.isPending}
					onSelect={(theme) => preferences.mutate({ theme })}
				/>
			</div>

			<Toast
				toasts={
					preferences.isError
						? [
								{
									id: 0,
									type: "error",
									msg: `${m.prefs_notSaved()} ${errorMessage(preferences.error)}`,
								},
							]
						: []
				}
				remove={() => preferences.reset()}
			/>
		</header>
	);
}
