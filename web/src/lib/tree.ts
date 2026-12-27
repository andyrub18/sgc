/** An item of a tree sent as a flat list: each names its parent, and siblings come in the order to show them. */
export type TreeItem = { id: string; parentId: string | null };

/** A row of the tree as it shows: an item whose ancestors are all open. */
export type TreeRow<T extends TreeItem> = {
	item: T;
	/** 1 for the top level, as `aria-level` counts. */
	level: number;
	/** The item's place among its siblings, from 1, and how many they are. */
	position: number;
	siblings: number;
	hasChildren: boolean;
};

/** Each item's children, in the order given. An item whose parent isn't in the list is at the top level, under `null`. */
function childrenByParent<T extends TreeItem>(
	items: readonly T[],
): Map<string | null, T[]> {
	const ids = new Set(items.map((item) => item.id));
	const children = new Map<string | null, T[]>();
	for (const item of items) {
		const parentId =
			item.parentId !== null && ids.has(item.parentId) ? item.parentId : null;
		const siblings = children.get(parentId);
		if (siblings) siblings.push(item);
		else children.set(parentId, [item]);
	}
	return children;
}

/**
 * The rows to show, from top to bottom: every item but those under a collapsed one.
 * An item whose parent isn't in the list shows at the top level, rather than not at all.
 */
export function visibleRows<T extends TreeItem>(
	items: readonly T[],
	collapsed: ReadonlySet<string>,
): TreeRow<T>[] {
	const children = childrenByParent(items);
	const rows: TreeRow<T>[] = [];
	const addLevel = (parentId: string | null, level: number) => {
		const siblings = children.get(parentId) ?? [];
		for (const [index, item] of siblings.entries()) {
			rows.push({
				item,
				level,
				position: index + 1,
				siblings: siblings.length,
				hasChildren: children.has(item.id),
			});
			if (!collapsed.has(item.id)) addLevel(item.id, level + 1);
		}
	};
	addLevel(null, 1);
	return rows;
}

/** The ancestors of the item `id`, the top one first. */
export function ancestors<T extends TreeItem>(
	items: readonly T[],
	id: string,
): T[] {
	const byId = new Map(items.map((item) => [item.id, item]));
	const found: T[] = [];
	let parentId = byId.get(id)?.parentId ?? null;
	while (parentId !== null) {
		const parent = byId.get(parentId);
		if (parent === undefined || found.includes(parent)) break;
		found.unshift(parent);
		parentId = parent.parentId;
	}
	return found;
}

/** The ids of the item `id` and of every item under it. */
export function subtreeIds<T extends TreeItem>(
	items: readonly T[],
	id: string,
): Set<string> {
	const children = childrenByParent(items);
	const ids = new Set([id]);
	// The loop also goes through the ids that it adds.
	for (const parentId of ids) {
		for (const child of children.get(parentId) ?? []) ids.add(child.id);
	}
	return ids;
}
