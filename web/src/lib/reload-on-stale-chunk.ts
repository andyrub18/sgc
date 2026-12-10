// After a deploy, a page opened before it can ask for a route chunk that the new build no longer has,
// and the navigation fails. Reloading fetches the new build. A second failure moments later means the
// chunk is really missing, so the error is left to show instead of reloading in a loop.

const lastReloadKey = "sgc.stale-chunk-reload";
const minIntervalMs = 10_000;

/** Listens for Vite's failed dynamic imports. Returns a function that stops listening. */
export function reloadOnStaleChunk(
	reload: () => void = () => window.location.reload(),
): () => void {
	function onPreloadError(event: Event) {
		const last = Number(sessionStorage.getItem(lastReloadKey) ?? 0);
		if (Date.now() - last < minIntervalMs) return;

		sessionStorage.setItem(lastReloadKey, String(Date.now()));
		event.preventDefault();
		reload();
	}

	window.addEventListener("vite:preloadError", onPreloadError);
	return () => window.removeEventListener("vite:preloadError", onPreloadError);
}
