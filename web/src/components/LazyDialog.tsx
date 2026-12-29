import { type ReactNode, Suspense } from "react";
import Modal from "#/components/Modal";
import Skeleton from "#/components/Skeleton";

type LazyDialogProps = {
	/** The dialog's title. */
	title: string;
	onClose: () => void;
	/** The class of the height that its content takes, about. */
	height: string;
	/** The dialog, a `lazy()` component. */
	children: ReactNode;
};

/** A dialog whose code loads when it opens (`docs/UI.md`, Performance Budget): its frame shows at once, and can be closed meanwhile. */
export function LazyDialog({
	title,
	onClose,
	height,
	children,
}: LazyDialogProps) {
	return (
		<Suspense
			fallback={
				<Modal title={title} onClose={onClose}>
					<Skeleton className={height} />
				</Modal>
			}
		>
			{children}
		</Suspense>
	);
}
