type ErrorMessages = ReadonlyMap<string, () => string>;

let loaded: ErrorMessages | undefined;
let loading: Promise<void> | undefined;

/** The messages of the API's codes, once they're loaded. */
export function loadedErrorMessages(): ErrorMessages | undefined {
	return loaded;
}

/**
 * Loads the messages of the API's codes, once. They grow with each phase, for errors that most visits never see: no page waits for them.
 * `unwrap()` loads them before it throws, so an `ApiError` always finds its message. A page that shows codes from an answer
 * that succeeded, such as an import's report, awaits this first.
 * It never fails: without them, an error shows the general message, and the next one tries again.
 */
export function loadErrorMessages(): Promise<void> {
	loading ??= import("./server-error-messages").then(
		({ serverErrorMessages }) => {
			loaded = serverErrorMessages;
		},
		() => {
			loading = undefined;
		},
	);
	return loading;
}
