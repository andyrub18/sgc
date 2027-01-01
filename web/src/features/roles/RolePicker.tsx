import Picker, { type PickerFieldProps } from "#/components/Picker";
import { matchesSearch } from "#/lib/text-search";
import { m } from "#/paraglide/messages";
import { rolesQuery } from "./queries";

const maxRoles = 50;

/** A role to choose, by a part of its name. The browser searches: an organization has a few dozen at most. */
export function RolePicker(props: PickerFieldProps) {
	return (
		<Picker
			{...props}
			placeholder={m.picker_role()}
			minLength={0}
			query={() => rolesQuery}
			toOptions={(roles, text) => {
				const found = roles.filter(({ name }) => matchesSearch(text, name));
				return {
					options: found
						.slice(0, maxRoles)
						.map(({ id, name, description }) => ({
							id,
							label: name,
							detail: description || undefined,
						})),
					more: found.length > maxRoles,
				};
			}}
		/>
	);
}
