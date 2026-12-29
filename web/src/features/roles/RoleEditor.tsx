import { lazy, Suspense } from "react";
import Modal from "#/components/Modal";
import Skeleton from "#/components/Skeleton";
import type { RoleDialogProps } from "./RoleDialog";

const RoleDialog = lazy(() => import("./RoleDialog"));

/** The dialog that creates or changes a role. Its form loads when it first opens: a form's code is heavy, and most visits only read. */
export function RoleEditor(props: RoleDialogProps) {
	return (
		<Suspense
			fallback={
				<Modal title={props.title} onClose={props.onClose}>
					<Skeleton className="h-96" />
				</Modal>
			}
		>
			<RoleDialog {...props} />
		</Suspense>
	);
}
