import { QueryClientProvider } from "@tanstack/react-query";
import { RouterProvider } from "@tanstack/react-router";
import { render } from "@testing-library/react";
import { createQueryClient } from "#/api/query-client";
import { ThemeProvider } from "#/components/theme-provider";
import { createAppRouter } from "#/router";

/**
 * The whole app at `path`, as `main.tsx` renders it. The router uses jsdom's browser history, so Paraglide reads the language
 * from the URL as it does in the browser: `/` is French, `/en/…` English.
 */
export function renderApp(path: string) {
	window.history.replaceState(null, "", path);
	const queryClient = createQueryClient();
	const router = createAppRouter(queryClient);
	render(
		<QueryClientProvider client={queryClient}>
			<ThemeProvider>
				<RouterProvider router={router} />
			</ThemeProvider>
		</QueryClientProvider>,
	);
	return { queryClient, router };
}

/** Where the browser is: path and query. */
export function currentUrl(): string {
	return window.location.pathname + window.location.search;
}
