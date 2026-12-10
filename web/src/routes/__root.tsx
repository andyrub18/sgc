import type { QueryClient } from "@tanstack/react-query";
import { createRootRouteWithContext, Outlet } from "@tanstack/react-router";
import { lazy, Suspense } from "react";

type RouterContext = {
	queryClient: QueryClient;
};

// A production build replaces import.meta.env.DEV with false, so the devtools never reach its bundle.
const Devtools = import.meta.env.DEV
	? lazy(() => import("#/components/Devtools"))
	: () => null;

export const Route = createRootRouteWithContext<RouterContext>()({
	component: RootLayout,
});

function RootLayout() {
	return (
		<>
			<Outlet />
			<Suspense>
				<Devtools />
			</Suspense>
		</>
	);
}
