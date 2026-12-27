import type { QueryClient } from "@tanstack/react-query";
import {
	createRootRouteWithContext,
	Link,
	Outlet,
} from "@tanstack/react-router";
import { lazy, Suspense } from "react";
import { useDocumentTitle } from "#/lib/use-document-title";
import { m } from "#/paraglide/messages";

type RouterContext = {
	queryClient: QueryClient;
};

// A production build replaces import.meta.env.DEV with false, so the devtools never reach its bundle.
const Devtools = import.meta.env.DEV
	? lazy(() => import("#/components/Devtools"))
	: () => null;

export const Route = createRootRouteWithContext<RouterContext>()({
	component: RootLayout,
	notFoundComponent: NotFound,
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

// A path no route has, signed in or not: the landing page sends a signed-in user on to the dashboard.
function NotFound() {
	useDocumentTitle(m.notFound_title());

	return (
		<main className="min-h-screen flex items-center justify-center p-6 bg-surf2">
			<div className="w-full max-w-sm rounded-xl border border-border bg-surf p-6 text-center">
				<h1 className="mb-1 text-base font-bold text-text-col">
					{m.notFound_title()}
				</h1>
				<p className="mb-5 text-sm text-muted">{m.notFound_desc()}</p>
				<Link
					to="/"
					className="inline-flex min-h-11 items-center rounded-lg border border-border bg-surf2 px-4 text-sm font-bold text-text-col hover:border-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text"
				>
					{m.notFound_home()}
				</Link>
			</div>
		</main>
	);
}
