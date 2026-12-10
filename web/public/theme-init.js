// Applies the stored theme before the app renders, so dark mode doesn't flash light on every load.
// It's a file rather than an inline script so that the Content Security Policy can stay at script-src 'self'.
// It isn't fingerprinted: the Host serves it without long-lived caching, like index.html.
// Same key as src/theme.ts.
try {
	if (localStorage.getItem("sgc.theme") === "dark") {
		document.documentElement.classList.add("dark");
	}
} catch {
	// Storage unavailable (privacy settings): the light theme applies.
}
