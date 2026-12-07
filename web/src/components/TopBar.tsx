import { useRouterState } from "@tanstack/react-router";
import { BookOpen, Menu } from "lucide-react";
import { m } from "#/paraglide/messages";
import { LanguageSwitcher } from "./language-switcher";
import { ModeToggle } from "./mode-toggle";

type TopBarProps = {
	onMenuOpen: () => void;
	onTourOpen: () => void;
};

const PAGE_TITLES: Record<string, () => string> = {
	"/dashboard": m.nav_dashboard,
	"/repository": m.nav_repo,
	"/sops": m.nav_sops,
	"/sop-editor": m.nav_sops,
	"/versions": m.nav_sops,
	"/workflow": m.nav_workflow,
	"/audit": m.nav_audit,
	"/search": m.nav_search,
	"/onboarding": m.nav_onboarding,
	"/settings": m.nav_settings,
};

function usePageTitle(): string {
	const { location } = useRouterState();
	const match = Object.keys(PAGE_TITLES).find((key) =>
		location.pathname.startsWith(key),
	);
	return match ? PAGE_TITLES[match]() : "";
}

export default function TopBar({ onMenuOpen, onTourOpen }: TopBarProps) {
	const title = usePageTitle();

	return (
		<header className="h-13 shrink-0 border-b border-sb-border bg-sidebar flex items-center px-4 gap-3">
			{/* Mobile hamburger */}
			<button
				type="button"
				onClick={onMenuOpen}
				aria-label="Ouvrir le menu"
				className="md:hidden w-8 h-8 rounded-lg flex items-center justify-center text-muted hover:bg-surf2"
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
				<LanguageSwitcher />
				<ModeToggle />
			</div>
		</header>
	);
}
