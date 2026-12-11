import type { ProxyOptions } from "vite";
import { afterEach, describe, expect, it, vi } from "vitest";

async function loadConfig() {
	vi.resetModules();
	return (await import("./vite.config")).default;
}

function proxyOf(config: Awaited<ReturnType<typeof loadConfig>>) {
	return config.server?.proxy as Record<string, ProxyOptions>;
}

describe("the development proxy", () => {
	afterEach(() => vi.unstubAllEnvs());

	it("forwards the Host's paths to the URL the AppHost gives", async () => {
		vi.stubEnv("SGC_HOST_URL", "http://localhost:6123");

		const proxy = proxyOf(await loadConfig());

		expect(proxy).toEqual({
			"/api/": { target: "http://localhost:6123" },
			"/bff/": { target: "http://localhost:6123" },
			"/signin-oidc": { target: "http://localhost:6123" },
			"/signout-callback-oidc": { target: "http://localhost:6123" },
		});
	});

	it("forwards to the Host's http launch profile when Vite runs alone", async () => {
		vi.stubEnv("SGC_HOST_URL", "");

		const proxy = proxyOf(await loadConfig());

		expect(Object.values(proxy).map((options) => options.target)).toEqual([
			"http://localhost:5180",
			"http://localhost:5180",
			"http://localhost:5180",
			"http://localhost:5180",
		]);
	});

	it("keeps the browser's Host header", async () => {
		const proxy = proxyOf(await loadConfig());

		for (const options of Object.values(proxy)) {
			expect(options.changeOrigin).toBeFalsy();
		}
	});
});
