import Picker, {
	type PickerFieldProps,
	type PickerOptions,
} from "#/components/Picker";
import { matchesSearch } from "#/lib/text-search";
import { ancestors } from "#/lib/tree";
import { m } from "#/paraglide/messages";
import type { Destinations } from "./actions";
import { type OrgUnit, unitsQuery } from "./queries";

const maxUnits = 50;

/** The id of the choice that isn't a unit: the top level of the org chart. */
export const topLevelId = "";

/**
 * The units whose name or code holds each word of `text`, each with its code and the units above it.
 * With `destinations`, only those among them, after the top level when it's one.
 */
function findUnits(
	units: readonly OrgUnit[],
	text: string,
	destinations: Destinations | undefined,
): PickerOptions {
	const found = units.filter(
		({ id, name, code }) =>
			destinations?.unitIds.has(id) !== false &&
			matchesSearch(text, name, code),
	);
	const options = found.slice(0, maxUnits).map(({ id, name, code }) => {
		const path = ancestors(units, id).map((unit) => unit.name);
		return {
			id,
			label: name,
			detail: [code, path.join(" › ")].filter(Boolean).join(" · "),
		};
	});
	const topLevel = m.organization_topLevel();
	return {
		options:
			destinations?.topLevel && matchesSearch(text, topLevel)
				? [{ id: topLevelId, label: topLevel }, ...options]
				: options,
		more: found.length > maxUnits,
	};
}

type OrgUnitPickerProps = PickerFieldProps & {
	/** Where a unit or a position can move, to choose among these places only: any unit by default. */
	destinations?: Destinations;
};

/** An active org unit to choose, by a part of its name or its code. The browser searches: it has the whole org chart, as the tree shows it. */
export function OrgUnitPicker({ destinations, ...props }: OrgUnitPickerProps) {
	return (
		<Picker
			{...props}
			placeholder={m.picker_unit()}
			minLength={0}
			query={() => unitsQuery}
			toOptions={({ items }, text) => findUnits(items, text, destinations)}
		/>
	);
}
