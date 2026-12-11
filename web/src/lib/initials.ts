/** Up to two letters for an avatar: the first letter of the name's first two words, or "?" for an empty name. */
export function initials(name: string): string {
	const letters = name
		.split(/\s+/)
		.filter((word) => word !== "")
		.slice(0, 2)
		// The first character, not the first UTF-16 unit, which would cut a letter outside the Basic Multilingual Plane in half.
		.map((word) => [...word][0]);
	return letters.length > 0 ? letters.join("").toUpperCase() : "?";
}
