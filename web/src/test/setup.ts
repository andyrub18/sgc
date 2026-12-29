import { configure } from "@testing-library/react";
import { loadErrorMessages } from "#/api/load-error-messages";

// Runs before each test file. The first load of the API's error messages compiles a file for each one, which can take longer than
// the second that `findBy` waits: a test that shows an error would fail now and then. `load-error-messages.test.tsx` starts without them.
await loadErrorMessages();

// How long `findBy` and `waitFor` wait: 1 s by default, which a page that opens for the first time in a file can pass, while it's compiled.
configure({ asyncUtilTimeout: 5000 });

// jsdom has no layout, so it leaves these out.
Element.prototype.scrollIntoView = () => {};
Element.prototype.scrollTo = () => {};
