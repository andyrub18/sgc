import { createFileRoute, Outlet } from "@tanstack/react-router";
import { useState } from "react";
import Footer from "#/components/Footer";
import ProductTour from "#/components/ProductTour";
import Sidebar from "#/components/SideBar";
import TopBar from "#/components/TopBar";
import { markTourCompleted, stubUser } from "#/features/session/stub";

export const Route = createFileRoute("/_main")({
	// G4: beforeLoad loads /bff/user and sends anonymous users to the landing page.
	loader: () => ({ tourCompleted: stubUser.tourCompleted }),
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
