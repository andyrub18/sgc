import type { UseInfiniteQueryResult } from "@tanstack/react-query";
import { type RefObject, useEffect, useRef } from "react";
import Button from "#/components/Button";
import ErrorNotice from "#/components/ErrorNotice";
import { m } from "#/paraglide/messages";

type MoreRowsProps = {
	/** The list, whose children are its rows. */
	list: RefObject<HTMLElement | null>;
	/** How many rows it has. */
	count: number;
	query: Pick<
		UseInfiniteQueryResult,
		| "error"
		| "fetchNextPage"
		| "hasNextPage"
		| "isError"
		| "isFetchingNextPage"
		| "isFetchNextPageError"
		| "refetch"
	>;
};

/**
 * What follows a list that the server gives a page at a time: "Show more", or why the rows couldn't be loaded.
 * The reading then goes on at the first of the new rows, on its link, or on the row itself where it takes the focus.
 */
export function MoreRows({ list, count, query }: MoreRowsProps) {
	const button = useRef<HTMLButtonElement>(null);
	const firstNew = useRef<number | null>(null);
	useEffect(() => {
		if (firstNew.current === null || count <= firstNew.current) return;
		const row = list.current?.children[firstNew.current];
		firstNew.current = null;
		// Unless the user went elsewhere meanwhile. The button is gone after the last page, and the focus with it.
		if (
			document.activeElement === button.current ||
			document.activeElement === document.body
		) {
			(row?.querySelector("a") ?? (row as HTMLElement | undefined))?.focus();
		}
	}, [count, list]);

	if (query.isError) {
		return (
			<ErrorNotice
				error={query.error}
				onRetry={() =>
					void (query.isFetchNextPageError
						? query.fetchNextPage()
						: query.refetch())
				}
			/>
		);
	}
	// Nor is there a next page while the rows of another search or filter still show.
	if (!query.hasNextPage) return null;
	return (
		<div>
			<Button
				ref={button}
				type="button"
				v="outline"
				className="min-h-11"
				// It stays enabled while the rows load, so that it keeps the focus.
				aria-disabled={query.isFetchingNextPage}
				onClick={() => {
					if (query.isFetchingNextPage) return;
					firstNew.current = count;
					void query.fetchNextPage();
				}}
			>
				{m.c_more()}
			</Button>
		</div>
	);
}
