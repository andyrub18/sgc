/// <reference types="vitest/config" />
import { paraglideVitePlugin } from "@inlang/paraglide-js";
import babel from "@rolldown/plugin-babel";
import tailwindcss from "@tailwindcss/vite";
import { tanstackRouter } from "@tanstack/router-plugin/vite";
import viteReact, { reactCompilerPreset } from "@vitejs/plugin-react";
import { defineConfig } from "vite";
import { configDefaults } from "vitest/config";
import { messageReport } from "./scripts/message-report.mjs";

// In development the SPA and the API share one origin, http://localhost:3000, as in production, where the Host serves the SPA (I6).
// Vite forwards the Host's paths to it: the session cookie stays first-party, and Keycloak's redirect URIs point at port 3000.
// The AppHost sets SGC_HOST_URL to the Host's http endpoint. Without it, Vite uses the Host's http launch profile, for
// `dotnet run --project backend/src/Sgc.Host` beside `npm run dev`.
const hostUrl = process.env.SGC_HOST_URL || "http://localhost:5180";

// The API, the BFF endpoints, and OpenID Connect's callbacks: Keycloak posts the sign-in back to /signin-oidc (form_post).
const hostPaths = ["/api/", "/bff/", "/signin-oidc", "/signout-callback-oidc"];

const config = defineConfig({
	resolve: { tsconfigPaths: true },
	server: {
		// The Host builds its redirect URIs from Bff:PublicOrigin, so the requests keep the browser's Host header.
		proxy: Object.fromEntries(
			hostPaths.map((path) => [path, { target: hostUrl }]),
		),
	},
	build: {
		// dist/.vite/manifest.json maps each route to its chunks: scripts/check-size.mjs reads it.
		manifest: true,
		rolldownOptions: {
			treeshake: {
				// Every module that shows a message imports it through paraglide/messages.js, which exports them all. Unless Rolldown knows
				// that these generated modules only define functions, it keeps the whole list with the first module that asks for one:
				// each page's messages would then load with the landing page.
				moduleSideEffects: [
					{
						test: /[\\/]src[\\/]paraglide[\\/]messages/,
						sideEffects: false,
					},
				],
			},
		},
	},
	plugins: [
		// Before the React plugin. Each route's component becomes its own chunk, loaded when the route is visited. Its loader too
		// (TanStack splits only the components by default): otherwise what a loader imports, such as a page's queries, would load with the landing page.
		tanstackRouter({
			target: "react",
			autoCodeSplitting: true,
			codeSplittingOptions: {
				defaultBehavior: [
					["loader"],
					["component"],
					["errorComponent"],
					["notFoundComponent"],
				],
			},
		}),
		messageReport(),
		viteReact(),
		babel({ presets: [reactCompilerPreset()] }),
		tailwindcss(),
		paraglideVitePlugin({
			project: "./project.inlang",
			outdir: "./src/paraglide",
			outputStructure: "message-modules",
			cookieName: "PARAGLIDE_LOCALE",
			// Detection priority: URL path > cookie > browser preference > default
			strategy: ["url", "cookie", "preferredLanguage", "baseLocale"],
			urlPatterns: [
				{
					pattern: "/:path(.*)?",
					localized: [
						["ht", "/ht/:path(.*)?"], // Haitian Creole: /ht/...
						["en", "/en/:path(.*)?"], // English: /en/...
						["fr", "/:path(.*)?"], // default: no prefix
					],
				},
			],
		}),
	],
	test: {
		environment: "jsdom",
		setupFiles: ["./src/test/setup.ts"],
		// The first test of a file compiles the pages it opens, which takes seconds on a busy machine (5 s by default).
		testTimeout: 20_000,
		// Playwright runs e2e/ against the running stack (npm run e2e).
		exclude: [...configDefaults.exclude, "e2e/**"],
		// Node 25+ defines its own localStorage, which hides jsdom's (and is undefined without --localstorage-file).
		execArgv: ["--no-experimental-webstorage"],
	},
});

export default config;
