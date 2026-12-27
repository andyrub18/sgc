import Picker, {
	type PickerFieldProps,
	type PickerOptions,
} from "#/components/Picker";
import { matchesSearch } from "#/lib/text-search";
import { ancestors } from "#/lib/tree";
import { m } from "#/paraglide/messages";
import { type OrgUnit, unitsQuery } from "./queries";

const maxUnits = 50;

/** The units whose name or code holds each word of `text`, each with its code and the units above it. */
function findUnits(units: readonly OrgUnit[], text: string): PickerOptions {
	const found = units.filter(({ name, code }) =>
		matchesSearch(text, name, code),
	);
	return {
		options: found.slice(0, maxUnits).map(({ id, name, code }) => {
			const path = ancestors(units, id).map((unit) => unit.name);
			return {
				id,
				label: name,
				detail: [code, path.join(" › ")].filter(Boolean).join(" · "),
			};
		}),
		more: found.length > maxUnits,
	};
}

/** An active org unit to choose, by a part of its name or its code. The browser searches: it has the whole org chart, as the tree shows it. */
export function OrgUnitPicker(props: PickerFieldProps) {
	return (
		<Picker
			{...props}
			placeholder={m.picker_unit()}
			minLength={0}
			query={() => unitsQuery}
			toOptions={({ items }, text) => findUnits(items, text)}
		/>
	);
}
