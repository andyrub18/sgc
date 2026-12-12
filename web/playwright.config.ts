import { defineConfig, devices } from "@playwright/test";

// The exit demo's smoke test (Phase 0 task I7), in a browser, against the whole local stack: start it with
// `dotnet run --project backend/src/Sgc.AppHost`, then run `npm run e2e`. Once per machine, `npx playwright install chromium --only-shell`.
// CI uses the Chrome already installed on GitHub's runners.
export default defineConfig({
	testDir: "e2e",
	// One run of the demo signs in four times, through Keycloak.
	timeout: 180_000,
	expect: { timeout: 15_000 },
	// The tests share one tenant and its accounts.
	workers: 1,
	forbidOnly: Boolean(process.env.CI),
	reporter: process.env.CI
		? [["list"], ["html", { open: "never" }]]
		: [["list"]],
	use: {
		...devices["Desktop Chrome"],
		...(process.env.CI ? { channel: "chrome" } : {}),
		// The AppHost's fixed web origin (G9), the only one that Keycloak's client accepts.
		baseURL: "http://localhost:3000",
		locale: "fr-FR",
		trace: "retain-on-failure",
		screenshot: "only-on-failure",
	},
});
