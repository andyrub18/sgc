import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { reloadOnStaleChunk } from "./reload-on-stale-chunk";

function failChunkLoad(): Event {
	const event = new Event("vite:preloadError", { cancelable: true });
	window.dispatchEvent(event);
	return event;
}

describe("reloadOnStaleChunk", () => {
	let stop: () => void = () => {};

	beforeEach(() => {
		sessionStorage.clear();
		vi.useFakeTimers();
		vi.setSystemTime(new Date("2026-12-10T12:00:00Z"));
	});

	afterEach(() => {
		stop();
		vi.useRealTimers();
	});

	it("reloads the page when a chunk fails to load, and stops the error", () => {
		const reload = vi.fn();
		stop = reloadOnStaleChunk(reload);

		const event = failChunkLoad();

		expect(reload).toHaveBeenCalledTimes(1);
		expect(event.defaultPrevented).toBe(true);
	});

	it("lets the error through when it reloaded moments ago, so a missing chunk can't loop", () => {
		const reload = vi.fn();
		stop = reloadOnStaleChunk(reload);
		failChunkLoad();

		vi.advanceTimersByTime(2_000);
		const second = failChunkLoad();

		expect(reload).toHaveBeenCalledTimes(1);
		expect(second.defaultPrevented).toBe(false);
	});

	it("reloads again once the interval has passed", () => {
		const reload = vi.fn();
		stop = reloadOnStaleChunk(reload);
		failChunkLoad();

		vi.advanceTimersByTime(11_000);
		failChunkLoad();

		expect(reload).toHaveBeenCalledTimes(2);
	});
});
