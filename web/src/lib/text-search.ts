/** A text to search for, on one line: a pasted tab or line break is a space, as the API accepts no other. */
export function searchText(text: string): string {
	return text.trim().replace(/\s+/g, " ");
}

// Without its case and accents, as the API's searches compare (`unaccent`), which also writes `œ` as two letters.
const fold = (text: string) =>
	text
		.normalize("NFD")
		.replace(/\p{M}/gu, "")
		.toLowerCase()
		.replaceAll("œ", "oe");

/** Whether each word of `search` is in one of `texts`, in any order: "ville petion" finds "Agence de Pétion-Ville". */
export function matchesSearch(
	search: string,
	...texts: readonly string[]
): boolean {
	const folded = texts.map(fold);
	return fold(searchText(search))
		.split(" ")
		.every((word) => folded.some((text) => text.includes(word)));
}
