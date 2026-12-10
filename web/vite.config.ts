/// <reference types="vitest/config" />
import { paraglideVitePlugin } from "@inlang/paraglide-js";
import babel from "@rolldown/plugin-babel";
import tailwindcss from "@tailwindcss/vite";
import { devtools } from "@tanstack/devtools-vite";
import { tanstackRouter } from "@tanstack/router-plugin/vite";
import viteReact, { reactCompilerPreset } from "@vitejs/plugin-react";
import { defineConfig } from "vite";

const config = defineConfig({
	resolve: { tsconfigPaths: true },
	plugins: [
		devtools(),
		// Before the React plugin. Each route's component becomes its own chunk, loaded when the route is visited.
		tanstackRouter({ target: "react", autoCodeSplitting: true }),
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
		// Node 25+ defines its own localStorage, which hides jsdom's (and is undefined without --localstorage-file).
		execArgv: ["--no-experimental-webstorage"],
	},
});

export default config;
