import { useQueryClient } from "@tanstack/react-query";
import { useNavigate } from "@tanstack/react-router";
import { Pencil, Trash2 } from "lucide-react";
import { useState } from "react";
import Button from "#/components/Button";
import ConfirmDialog from "#/components/ConfirmDialog";
import { m } from "#/paraglide/messages";
import { useDeleteRole } from "./changes";
import { type Role, roleKeys } from "./queries";
import { RoleEditor } from "./RoleEditor";

/** Changes the role, or deletes it. The administrator role is always there: it has no Delete button. */
export function RoleActions({ role }: { role: Role }) {
	// The role as it was when the dialog opened: the page shows the new one as soon as it changes, here or elsewhere.
	const [open, setOpen] = useState<{
		action: "edit" | "delete";
		role: Role;
	} | null>(null);
	const close = () => setOpen(null);
	return (
		<div className="mt-4 flex flex-wrap gap-2">
			<Button
				type="button"
				v="outline"
				className="min-h-11"
				icon={<Pencil size={16} aria-hidden="true" />}
				onClick={() => setOpen({ action: "edit", role })}
			>
				{m.c_edit()}
			</Button>
			{!role.isBuiltIn && (
				<Button
					type="button"
					v="outline"
					className="min-h-11"
					icon={<Trash2 size={16} aria-hidden="true" />}
					onClick={() => setOpen({ action: "delete", role })}
				>
					{m.c_delete()}
				</Button>
			)}
			{open?.action === "edit" && (
				<RoleEditor
					title={m.roles_editTitle({ name: open.role.name })}
					initial={open.role}
					onClose={close}
					onDone={close}
				/>
			)}
			{open?.action === "delete" && (
				<DeleteRole role={open.role} onClose={close} />
			)}
		</div>
	);
}

function DeleteRole({ role, onClose }: { role: Role; onClose: () => void }) {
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
			title={m.roles_deleteTitle({ name: role.name })}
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
