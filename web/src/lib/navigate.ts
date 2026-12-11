/**
 * A full-page navigation, out of the SPA's router: to the BFF's sign-in, or to the identity provider's sign-out (ADR-0006).
 * The one place the app does it, so that tests can replace it: jsdom can't navigate.
 */
export function assignLocation(url: string): void {
	window.location.assign(url);
}
