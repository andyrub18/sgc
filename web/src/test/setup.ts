import { loadErrorMessages } from "#/api/load-error-messages";

// Runs before each test file. The first load of the API's error messages compiles a file for each one, which can take longer than
// the second that `findBy` waits: a test that shows an error would fail now and then. `load-error-messages.test.tsx` starts without them.
await loadErrorMessages();

// jsdom has no layout, so it leaves these out.
Element.prototype.scrollIntoView = () => {};
Element.prototype.scrollTo = () => {};
