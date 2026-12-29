import { useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "@tanstack/react-router";
import ConfirmDialog from "#/components/ConfirmDialog";
import { m } from "#/paraglide/messages";
import { useDeleteRole } from "./changes";
import { type Role, roleKeys } from "./queries";

type DeleteRoleProps = { title: string; role: Role; onClose: () => void };

/** Deletes a role that was never assigned, from its page. It loads when it opens: most visits only read the page. */
export default function DeleteRole({ title, role, onClose }: DeleteRoleProps) {
	const queryClient = useQueryClient();
	const navigate = useNavigate();
	const remove = useDeleteRole(role.id);
	const leave = async () => {
		// In the place of the role's page, which has nothing to show any more.
		await navigate({ to: "/roles", replace: true });
		// Or an older entry of the browser's history would still show the role, from memory.
		queryClient.removeQueries({ queryKey: roleKeys.details(role.id) });
	};
	return (
		<ConfirmDialog
			title={title}
			text={m.roles_deleteText()}
			submitLabel={m.c_delete()}
			onConfirm={() =>
				remove.mutateAsync(undefined, { onSuccess: () => void leave() })
			}
			error={remove.error}
			onClose={onClose}
		/>
	);
}
