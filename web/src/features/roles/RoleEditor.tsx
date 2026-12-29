import { lazy } from "react";
import { LazyDialog } from "#/components/LazyDialog";
import type { RoleDialogProps } from "./RoleDialog";

const RoleDialog = lazy(() => import("./RoleDialog"));

/** The dialog that creates or changes a role. Its form loads when it first opens: a form's code is heavy, and most visits only read. */
export function RoleEditor(props: RoleDialogProps) {
	return (
		<LazyDialog title={props.title} onClose={props.onClose} height="h-96">
			<RoleDialog {...props} />
		</LazyDialog>
	);
}
