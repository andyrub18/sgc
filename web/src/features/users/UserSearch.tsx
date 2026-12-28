import { useEffect, useRef, useState } from "react";
import TextField from "#/components/TextField";
import { searchText } from "#/lib/text-search";
import { m } from "#/paraglide/messages";

/** How long the user stops typing before the search starts, in milliseconds. */
const typingPause = 250;

type UserSearchProps = {
	/** What the list is searched for, from the page's address. */
	search: string;
	onSearch: (search: string) => void;
};

/** The field that searches the list as the user types. It follows the address when that changes otherwise, as with the browser's Back. */
export function UserSearch({ search, onSearch }: UserSearchProps) {
	const [typed, setTyped] = useState(search);
	// The search asked for last, here or by the address, and the one the address held at the last render.
	const [asked, setAsked] = useState(search);
	const [seen, setSeen] = useState(search);
	if (search !== seen) {
		setSeen(search);
		if (search !== asked) {
			setAsked(search);
			setTyped(search);
		}
	}

	const timer = useRef<ReturnType<typeof setTimeout>>(undefined);
	// A search that comes after the user left the page would bring them back to it.
	useEffect(() => () => clearTimeout(timer.current), []);

	return (
		<TextField
			id="users-search"
			type="search"
			label={m.users_search()}
			value={typed}
			maxLength={100}
			autoComplete="off"
			spellCheck={false}
			onChange={({ target: { value } }) => {
				setTyped(value);
				clearTimeout(timer.current);
				timer.current = setTimeout(() => {
					const next = searchText(value);
					setAsked(next);
					onSearch(next);
				}, typingPause);
			}}
		/>
	);
}
