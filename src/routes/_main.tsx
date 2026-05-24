import { createFileRoute, Outlet, redirect } from "@tanstack/react-router";
import { useState } from "react";
import Footer from "#/components/Footer";
import Sidebar from "#/components/SideBar";
import TopBar from "#/components/TopBar";
import { getSession } from "#/lib/auth/authHandler";

export const Route = createFileRoute("/_main")({
	beforeLoad: async () => {
		const session = await getSession();
		if (!session) throw redirect({ to: "/" });
	},
	component: AuthenticatedLayout,
});

function AuthenticatedLayout() {
	const [sideBarOpen, setSideBarOpen] = useState(false);

	return (
		<div className="flex h-screen">
			<Sidebar open={sideBarOpen} onClose={() => setSideBarOpen(false)} />
			<div className="flex flex-col flex-1">
				<TopBar onMenuOpen={() => setSideBarOpen(true)} />
				<main className="flex-1 overflow-auto">
					<Outlet /> {/* child routes render here */}
				</main>
				<Footer />
			</div>
		</div>
	);
}
