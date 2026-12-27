import { ChevronRight } from "lucide-react";
import {
	type KeyboardEvent,
	type ReactNode,
	useEffect,
	useRef,
	useState,
} from "react";
import { ancestors, type TreeItem, visibleRows } from "#/lib/tree";

type TreeViewProps<T extends TreeItem> = {
	/** The tree's name, for screen readers. */
	label: string;
	/** Every item, siblings in the order to show them. */
	items: readonly T[];
	selectedId: string | null;
	onSelect: (item: T) => void;
	/** What a row shows, which is also its name: text, without a control in it. In the row's own colors: muted text is too faint on its backgrounds. */
	children: (item: T) => ReactNode;
};

/**
 * A tree (WAI-ARIA's tree view), all open at first. Tab enters it once, then the arrows move: up and down between the rows, right to open
 * an item or go to its first child, left to close it or go to its parent, Home and End to the ends. Enter or Space selects:
 * moving doesn't, so that going through the tree doesn't load each item. An item selected from elsewhere, such as the address,
 * or moved under another parent, comes into view, with the items above it open.
 */
export default function TreeView<T extends TreeItem>({
	label,
	items,
	selectedId,
	onSelect,
	children,
}: TreeViewProps<T>) {
	const treeRef = useRef<HTMLDivElement>(null);
	const [collapsed, setCollapsed] = useState<ReadonlySet<string>>(new Set());
	const [focusedId, setFocusedId] = useState<string | null>(null);
	const above = selectedId === null ? [] : ancestors(items, selectedId);
	// Where the selection is: another item, or the same one moved under another parent.
	const place = [...above.map(({ id }) => id), selectedId].join(" ");
	const [shownPlace, setShownPlace] = useState(place);
	if (place !== shownPlace) {
		setShownPlace(place);
		if (above.some(({ id }) => collapsed.has(id))) {
			const next = new Set(collapsed);
			for (const { id } of above) next.delete(id);
			setCollapsed(next);
		}
	}
	const rows = visibleRows(items, collapsed);

	// biome-ignore lint/correctness/useExhaustiveDependencies: it scrolls to a selection in a new place, not each time the tree changes.
	useEffect(() => {
		// To what the row shows, not to the row: under many levels, that starts far to the right.
		treeRef.current
			?.querySelector('[aria-selected="true"] > :last-child')
			?.scrollIntoView({ block: "nearest", inline: "nearest" });
	}, [place]);

	// The one row that Tab reaches: the last focused, else the selected one, or its closest ancestor that shows when it's under a closed item.
	const shows = (id: string) => rows.some((row) => row.item.id === id);
	const tabStop =
		[focusedId, selectedId]
			.filter((id) => id !== null)
			.flatMap((id) =>
				[...ancestors(items, id).map((item) => item.id), id].reverse(),
			)
			.find(shows) ?? rows[0]?.item.id;

	const toggle = (id: string) =>
		setCollapsed((current) => {
			const next = new Set(current);
			if (!next.delete(id)) next.add(id);
			return next;
		});

	const focusRow = (index: number) =>
		treeRef.current
			?.querySelectorAll<HTMLElement>('[role="treeitem"]')
			[index]?.focus();

	const handleKeyDown = (event: KeyboardEvent, index: number) => {
		// The browser's own shortcuts, such as Alt and Left to go back.
		if (event.altKey || event.ctrlKey || event.metaKey) return;
		const { item, hasChildren } = rows[index];
		const open = hasChildren && !collapsed.has(item.id);
		switch (event.key) {
			case "ArrowDown":
				focusRow(index + 1);
				break;
			case "ArrowUp":
				focusRow(index - 1);
				break;
			case "ArrowRight":
				if (open) focusRow(index + 1);
				else if (hasChildren) toggle(item.id);
				break;
			case "ArrowLeft":
				if (open) toggle(item.id);
				else focusRow(rows.findIndex((row) => row.item.id === item.parentId));
				break;
			case "Home":
				focusRow(0);
				break;
			case "End":
				focusRow(rows.length - 1);
				break;
			case "Enter":
			case " ":
				onSelect(item);
				break;
			default:
				return;
		}
		// The keys above would also scroll the page.
		event.preventDefault();
	};

	return (
		<div ref={treeRef} role="tree" aria-label={label} className="grid gap-0.5">
			{rows.map(({ item, level, position, siblings, hasChildren }, index) => {
				const open = hasChildren && !collapsed.has(item.id);
				const selected = item.id === selectedId;
				return (
					<div
						key={item.id}
						role="treeitem"
						aria-level={level}
						aria-posinset={position}
						aria-setsize={siblings}
						aria-expanded={hasChildren ? open : undefined}
						aria-selected={selected}
						tabIndex={item.id === tabStop ? 0 : -1}
						onFocus={() => setFocusedId(item.id)}
						onKeyDown={(event) => handleKeyDown(event, index)}
						onClick={() => onSelect(item)}
						style={{ paddingInlineStart: `${(level - 1) * 1.25}rem` }}
						className={`flex min-h-11 cursor-pointer items-center rounded-lg pe-3 text-sm ${
							selected
								? "bg-accent-light font-bold text-accent-text"
								: "text-text-col hover:bg-surf2"
						}`}
					>
						{hasChildren ? (
							// For the mouse only: the keyboard has the arrows, and screen readers `aria-expanded`.
							<span
								aria-hidden="true"
								onClick={(event) => {
									event.stopPropagation();
									toggle(item.id);
								}}
								className="flex h-11 w-11 shrink-0 items-center justify-center text-muted"
							>
								<ChevronRight
									size={16}
									className={`transition-transform ${open ? "rotate-90" : ""}`}
								/>
							</span>
						) : (
							<span aria-hidden="true" className="w-11 shrink-0" />
						)}
						<span className="min-w-0 flex-1 scroll-m-3">{children(item)}</span>
					</div>
				);
			})}
		</div>
	);
}
