import { useRouterState } from "@tanstack/react-router";
import { Menu } from "lucide-react";
import { m } from "#/paraglide/messages";
import { LanguageSwitcher } from "./language-switcher";
import { ModeToggle } from "./mode-toggle";

type TopBarProps = {
	onMenuOpen: () => void;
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

export default function TopBar({ onMenuOpen }: TopBarProps) {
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
				<LanguageSwitcher />
				<ModeToggle />
			</div>
		</header>
	);
}
