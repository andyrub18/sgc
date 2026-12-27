import Picker, { type PickerFieldProps } from "#/components/Picker";
import { m } from "#/paraglide/messages";
import { positionSearchQuery } from "./queries";

/** An active position to choose, by a part of its title or its code. Its unit tells it from another of the same title. */
export function PositionPicker(props: PickerFieldProps) {
	return (
		<Picker
			{...props}
			placeholder={m.picker_position()}
			minLength={0}
			query={positionSearchQuery}
			toOptions={({ items, nextCursor }) => ({
				options: items.map(({ id, title, code, unit }) => ({
					id,
					label: title,
					detail: `${code} · ${unit.name}`,
				})),
				more: nextCursor !== null,
			})}
		/>
	);
}
