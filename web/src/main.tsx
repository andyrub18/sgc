import { QueryClientProvider } from "@tanstack/react-query";
import { RouterProvider } from "@tanstack/react-router";
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { createQueryClient } from "#/api/query-client";
import { ThemeProvider } from "#/components/theme-provider";
import { reloadOnStaleChunk } from "#/lib/reload-on-stale-chunk";
import { getLocale } from "#/paraglide/runtime";
import { createAppRouter } from "#/router";
import "./styles.css";

// Changing the language reloads the page (Paraglide's URL strategy), so setting it once is enough.
document.documentElement.lang = getLocale();
reloadOnStaleChunk();

const queryClient = createQueryClient();
const router = createAppRouter(queryClient);

const root = document.getElementById("root");
if (!root) throw new Error("index.html has no #root element.");

createRoot(root).render(
	<StrictMode>
		<QueryClientProvider client={queryClient}>
			<ThemeProvider>
				<RouterProvider router={router} />
			</ThemeProvider>
		</QueryClientProvider>
	</StrictMode>,
);
