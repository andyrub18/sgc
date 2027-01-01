import { configure } from "@testing-library/react";
import { loadErrorMessages } from "#/api/load-error-messages";

// Runs before each test file. The first load of the API's error messages compiles a file for each one, which can take longer than
// the second that `findBy` waits: a test that shows an error would fail now and then. `load-error-messages.test.tsx` starts without them.
await loadErrorMessages();

// How long `findBy` and `waitFor` wait: 1 s by default. The first page or dialog that a file opens is compiled first, which takes 3 to 5 s when
// every core is busy. Less than a test's own limit (`testTimeout`), or a failure wouldn't say what was missing.
configure({ asyncUtilTimeout: 15_000 });

// jsdom has no layout, so it leaves these out.
Element.prototype.scrollIntoView = () => {};
Element.prototype.scrollTo = () => {};
