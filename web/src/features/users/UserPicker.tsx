import Picker, { type PickerFieldProps } from "#/components/Picker";
import { m } from "#/paraglide/messages";
import { lookupMaxUsers, lookupMinLength, userLookupQuery } from "./queries";

/** A user to choose, by a part of their name or address. */
export function UserPicker(props: PickerFieldProps) {
	return (
		<Picker
			{...props}
			placeholder={m.picker_user()}
			minLength={lookupMinLength}
			query={userLookupQuery}
			toOptions={({ items }) => ({
				options: items.map(({ id, displayName, email }) => ({
					id,
					label: displayName,
					detail: email ?? undefined,
				})),
				more: items.length >= lookupMaxUsers,
			})}
		/>
	);
}
