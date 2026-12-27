import { useEffect } from "react";

/**
 * Names the browser's tab after the page: "Paramètres · SGC". Screen readers read it first, and it tells tabs apart (WCAG 2.2, 2.4.2).
 * `index.html` shows "SGC" until the first page sets its own. A title stays until the next page sets one, so each page needs one.
 */
export function useDocumentTitle(page: string) {
	useEffect(() => {
		document.title = `${page} · SGC`;
	}, [page]);
}
