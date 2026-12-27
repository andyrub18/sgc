import { Link } from "@tanstack/react-router";
import {
	Activity,
	LayoutDashboard,
	Network,
	Settings,
	ShieldCheck,
	Users,
	X,
} from "lucide-react";
import type { ReactNode } from "react";
import { useEffect } from "react";
import {
	can,
	type Permission,
	permissions,
} from "#/features/session/permissions";
import type { CurrentUser } from "#/features/session/queries";
import { SignOutButton } from "#/features/session/SignOutButton";
import { initials } from "#/lib/initials";
import { m } from "#/paraglide/messages";
import type { OnClose } from "#/types";
import Avatar from "./Avatar";

type NavItem = {
	path:
		| "/dashboard"
		| "/organization"
		| "/users"
		| "/roles"
		| "/audit"
		| "/settings";
	label: string;
	icon: ReactNode;
	/** Shown only to a user who holds it. */
	permission?: Permission;
};

type SideBarProps = {
	user: CurrentUser;
	open: boolean;
	onClose: OnClose;
};

const linkClass =
	"flex items-center gap-2 w-full px-2.5 py-[7.5px] rounded-lg mb-px text-sm";

export default function SideBar({ user, open, onClose }: SideBarProps) {
	// The pages of Phases 0 and 1. The repository, SOPs, approvals, search and onboarding come back with their phases.
	const allMain: NavItem[] = [
		{
			path: "/dashboard",
			label: m.nav_dashboard(),
			icon: <LayoutDashboard size={16} />,
		},
		{
			path: "/organization",
			label: m.nav_organization(),
			icon: <Network size={16} />,
		},
		{
			path: "/users",
			label: m.nav_users(),
			icon: <Users size={16} />,
			permission: permissions.usersRead,
		},
		{
			path: "/roles",
			label: m.nav_roles(),
			icon: <ShieldCheck size={16} />,
			permission: permissions.rolesRead,
		},
		{
			path: "/audit",
			label: m.nav_audit(),
			icon: <Activity size={16} />,
			permission: permissions.auditRead,
		},
	];
	const main = allMain.filter(
		(item) => item.permission === undefined || can(user, item.permission),
	);
	const secondary: NavItem[] = [
		{
			path: "/settings",
			label: m.nav_settings(),
			icon: <Settings size={16} />,
		},
	];

	useEffect(() => {
		if (!open) return;
		const handleKey = (e: KeyboardEvent) => {
			if (e.key === "Escape") onClose();
		};
		document.addEventListener("keydown", handleKey);
		return () => document.removeEventListener("keydown", handleKey);
	}, [open, onClose]);

	// The Link marks its page as current (`aria-current`), sub-pages included.
	const navLink = (item: NavItem, idle: string) => (
		<Link
			key={item.path}
			to={item.path}
			onClick={onClose}
			className={linkClass}
			activeProps={{ className: "bg-sb-active text-sb-active-text font-bold" }}
			inactiveProps={{ className: idle }}
		>
			<span className="shrink-0">{item.icon}</span>
			<span className="flex-1 truncate">{item.label}</span>
		</Link>
	);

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
				{/* The organization, from the session: a branding change shows here as soon as it's saved. */}
				<div className="px-4 py-4.5 pb-3.5 border-b border-sb-border">
					<div className="flex items-center gap-2.5">
						<div className="w-8.5 h-8.5 rounded-[10px] shrink-0 bg-accent text-on-accent flex items-center justify-center">
							<span className="text-sm font-black">S</span>
						</div>
						<div className="flex-1 min-w-0">
							<div
								className="font-black text-sm text-text-col tracking-tight leading-tight truncate"
								title={user.tenant.displayName}
							>
								{user.tenant.displayName}
							</div>
							<div className="font-bold text-xs text-subtle tracking-widest mt-0.5">
								SGC
							</div>
						</div>
						<button
							type="button"
							onClick={onClose}
							aria-label={m.nav_closeMenu()}
							className="md:hidden w-11 h-11 -mr-2 shrink-0 rounded-lg flex items-center justify-center text-muted hover:bg-surf2 focus-visible:outline-2 focus-visible:outline-accent-text"
						>
							<X size={16} />
						</button>
					</div>
				</div>

				<nav className="flex-1 px-2 py-2.5 overflow-y-auto">
					{main.map((item) =>
						navLink(
							item,
							"bg-transparent text-muted font-medium hover:bg-surf2",
						),
					)}
					<div className="h-px bg-sb-border mx-1 my-2" />
					{secondary.map((item) =>
						navLink(
							item,
							"bg-transparent text-subtle font-medium hover:bg-surf2",
						),
					)}
				</nav>

				{/* The signed-in user */}
				<div className="p-3 border-t border-sb-border">
					<div className="flex flex-wrap items-center gap-2">
						<Avatar av={initials(user.displayName)} sz={30} />
						<div className="flex-1 min-w-0">
							<div
								className="text-xs font-bold text-text-col truncate leading-tight"
								title={user.displayName}
							>
								{user.displayName}
							</div>
							{user.email !== null && user.email !== user.displayName && (
								<div
									className="mt-0.5 text-xs text-subtle truncate"
									title={user.email}
								>
									{user.email}
								</div>
							)}
						</div>
						<SignOutButton />
					</div>
				</div>
			</div>
		</>
	);
}
