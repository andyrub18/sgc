import { createFileRoute, Outlet, redirect } from "@tanstack/react-router";
import { useState } from "react";
import Footer from "#/components/Footer";
import ProductTour from "#/components/ProductTour";
import Sidebar from "#/components/SideBar";
import TopBar from "#/components/TopBar";
import { getSession, markTourCompleted } from "#/lib/auth/authHandler";

export const Route = createFileRoute("/_main")({
	beforeLoad: async () => {
		const session = await getSession();
		if (!session) throw redirect({ to: "/" });
		return { session };
	},
	loader: async ({ context }) => {
		const tourCompleted =
			(context.session.user as { tourCompleted?: boolean }).tourCompleted ??
			false;
		return { tourCompleted };
	},
	component: AuthenticatedLayout,
});

function AuthenticatedLayout() {
	const { tourCompleted } = Route.useLoaderData();
	const [sideBarOpen, setSideBarOpen] = useState(false);
	const [tourOpen, setTourOpen] = useState(!tourCompleted);

	async function handleTourClose() {
		setTourOpen(false);
		await markTourCompleted();
	}

	return (
		<div className="flex h-screen">
			<Sidebar open={sideBarOpen} onClose={() => setSideBarOpen(false)} />
			<div className="flex flex-col flex-1">
				<TopBar
					onMenuOpen={() => setSideBarOpen(true)}
					onTourOpen={() => setTourOpen(true)}
				/>
				<main className="flex-1 overflow-auto">
					<Outlet /> {/* child routes render here */}
				</main>
				<Footer />
			</div>
			<ProductTour open={tourOpen} onClose={handleTourClose} />
		</div>
	);
}
