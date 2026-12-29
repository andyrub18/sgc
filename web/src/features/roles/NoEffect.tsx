import { m } from "#/paraglide/messages";
import { permissionLabels } from "./permission-labels";

/** The permissions that a role gives nothing of on an org unit. It loads when one does: few lists need the permissions' labels. */
export default function NoEffect({
	permissions,
}: {
	permissions: readonly string[];
}) {
	return (
		<p className="mt-0.5 text-xs">
			{m.roles_noEffect({
				permissions: permissionLabels(permissions).join(", "),
			})}
		</p>
	);
}
