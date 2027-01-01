import { Pencil, Trash2 } from "lucide-react";
import { lazy, useState } from "react";
import Button from "#/components/Button";
import { LazyDialog } from "#/components/LazyDialog";
import { m } from "#/paraglide/messages";
import type { Role } from "./queries";
import { RoleEditor } from "./RoleEditor";

const DeleteRole = lazy(() => import("./DeleteRole"));

/** Changes the role, or deletes it. The administrator role is always there: it has no Delete button. It loads for whoever may, after the page. */
export default function RoleActions({ role }: { role: Role }) {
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
				<LazyDialog
					title={deleteTitle(open.role)}
					onClose={close}
					height="h-24"
				>
					<DeleteRole
						title={deleteTitle(open.role)}
						role={open.role}
						onClose={close}
					/>
				</LazyDialog>
			)}
		</div>
	);
}

const deleteTitle = ({ name }: Role) => m.roles_deleteTitle({ name });
