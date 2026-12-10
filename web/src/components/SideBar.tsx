import { Link, useRouter, useRouterState } from "@tanstack/react-router";
import {
	Activity,
	BookOpen,
	ClipboardList,
	FileText,
	FolderOpen,
	LayoutDashboard,
	LogOut,
	Search,
	Settings,
} from "lucide-react";
import type { ReactNode } from "react";
import { useEffect } from "react";
import { stubUser } from "#/features/session/stub";
import { m } from "#/paraglide/messages";
import type { OnClose, RoleKey } from "#/types";
import Avatar from "./Avatar";
import RoleBadge from "./RoleBadge";

type NavItem = {
	path: string;
	label: string;
	icon: ReactNode;
	badge?: number;
	matchPaths?: string[];
};

type SideBarProps = {
	open: boolean;
	onClose: OnClose;
	wfCount?: number;
};

export default function SideBar({ open, onClose, wfCount = 0 }: SideBarProps) {
	const { location } = useRouterState();

	const main: NavItem[] = [
		{
			path: "/dashboard",
			label: m.nav_dashboard(),
			icon: <LayoutDashboard size={16} />,
		},
		{
			path: "/repository",
			label: m.nav_repo(),
			icon: <FolderOpen size={16} />,
		},
		{
			path: "/sops",
			label: m.nav_sops(),
			icon: <FileText size={16} />,
			matchPaths: ["/sops", "/sop-editor", "/versions"],
		},
		{
			path: "/workflow",
			label: m.nav_workflow(),
			icon: <ClipboardList size={16} />,
			badge: wfCount,
		},
		{
			path: "/audit",
			label: m.nav_audit(),
			icon: <Activity size={16} />,
		},
		{
			path: "/search",
			label: m.nav_search(),
			icon: <Search size={16} />,
		},
	];

	const sec: NavItem[] = [
		{
			path: "/onboarding",
			label: m.nav_onboarding(),
			icon: <BookOpen size={16} />,
		},
		{
			path: "/settings",
			label: m.nav_settings(),
			icon: <Settings size={16} />,
		},
	];

	const isActive = (item: NavItem): boolean => {
		const paths = item.matchPaths ?? [item.path];
		return paths.some((p) => location.pathname.startsWith(p));
	};

	useEffect(() => {
		if (!open) return;
		const handleKey = (e: KeyboardEvent) => {
			if (e.key === "Escape") onClose();
		};
		document.addEventListener("keydown", handleKey);
		return () => document.removeEventListener("keydown", handleKey);
	}, [open, onClose]);

	// G5: the user from useCurrentUser(). /bff/user returns permissions, not a role, so G5 also decides what replaces the badge.
	const name = stubUser.displayName;
	const initials = name
		? name
				.split(" ")
				.slice(0, 2)
				.map((n) => n[0])
				.join("")
				.toUpperCase()
		: "?";
	const displayName = name.split(" ").slice(0, 2).join(" ");
	const role: RoleKey = "Lecteur";

	return (
		<>
			{open && (
				<div
					className="fixed inset-0 bg-black/50 z-30 md:hidden"
					onClick={onClose}
					aria-hidden="true"
				/>
			)}
			<div
				className={[
					"w-54.5 shrink-0 bg-sidebar border-r border-sb-border flex flex-col",
					"h-full fixed inset-y-0 left-0 z-40 transition-transform duration-200",
					"md:static",
					open ? "translate-x-0" : "-translate-x-full md:translate-x-0",
				].join(" ")}
			>
				{/* Logo */}
				<div className="px-4 py-4.5 pb-3.5 border-b border-sb-border">
					<div className="flex items-center gap-2.5">
						<div className="w-8.5 h-8.5 rounded-[10px] shrink-0 bg-linear-to-br from-[#1D4ED8] to-[#7C3AED] flex items-center justify-center">
							<span className="text-white text-sm font-black">S</span>
						</div>
						<div className="flex-1">
							<div className="font-black text-sm text-text-col tracking-tight leading-none">
								SGC
							</div>
							<div className="font-bold text-xs text-subtle tracking-widest mt-0.5">
								BY KONBITEK
							</div>
						</div>
						<button
							type="button"
							onClick={onClose}
							aria-label="Fermer le menu"
							className="md:hidden w-7 h-7 rounded-lg flex items-center justify-center text-muted hover:bg-surf2"
						>
							✕
						</button>
					</div>
				</div>

				{/* Nav */}
				<nav className="flex-1 px-2 py-2.5 overflow-y-auto">
					{main.map((item) => {
						const active = isActive(item);
						return (
							<Link
								key={item.path}
								to={item.path as never}
								onClick={onClose}
								aria-current={active ? "page" : undefined}
								className={[
									"flex items-center gap-2 w-full px-2.5 py-[7.5px] rounded-lg mb-px text-sm",
									active
										? "bg-sb-active text-sb-active-text font-bold"
										: "bg-transparent text-muted font-medium hover:bg-surf2",
								].join(" ")}
							>
								<span className="shrink-0">{item.icon}</span>
								<span className="flex-1 truncate">{item.label}</span>
								{(item.badge ?? 0) > 0 && (
									<span className="bg-amber text-white text-xs font-extrabold px-1.5 py-px rounded-xl">
										{item.badge}
									</span>
								)}
							</Link>
						);
					})}

					<div className="h-px bg-sb-border mx-1 my-2" />

					{sec.map((item) => {
						const active = isActive(item);
						return (
							<Link
								key={item.path}
								to={item.path as never}
								aria-current={active ? "page" : undefined}
								className={[
									"flex items-center gap-2 w-full px-2.5 py-[7.5px] rounded-lg mb-px text-sm",
									active
										? "bg-sb-active text-sb-active-text font-bold"
										: "bg-transparent text-subtle font-medium hover:bg-surf2",
								].join(" ")}
							>
								<span className="shrink-0">{item.icon}</span>
								<span className="flex-1 truncate">{item.label}</span>
							</Link>
						);
					})}
				</nav>

				{/* Current user */}
				<div className="p-3 border-t border-sb-border">
					<div className="flex items-center gap-2">
						<Avatar av={initials} sz={30} />
						<div className="flex-1 min-w-0">
							<div className="text-xs font-bold text-text-col overflow-hidden text-ellipsis whitespace-nowrap leading-none">
								{displayName}
							</div>
							<div className="mt-0.5">
								<RoleBadge role={role} />
							</div>
						</div>
						<LogoutButton />
					</div>
				</div>
			</div>
		</>
	);
}

function LogoutButton() {
	const router = useRouter();

	// G4: POST /bff/logout, then go to the redirectUrl it returns.
	function handleLogout() {
		router.navigate({ to: "/" });
	}

	return (
		<button
			type="button"
			onClick={handleLogout}
			aria-label={m.nav_logout()}
			title={m.nav_logout()}
			className="w-7 h-7 shrink-0 rounded-lg flex items-center justify-center text-muted hover:bg-surf2 hover:text-red-500 transition-colors"
		>
			<LogOut size={15} />
		</button>
	);
}
