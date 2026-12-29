import Badge from "#/components/Badge";
import ConfirmDialog from "#/components/ConfirmDialog";
import { m } from "#/paraglide/messages";
import { useDeactivateUser, useReactivateUser } from "./changes";
import type { User } from "./queries";

type UserDialogProps = {
	title: string;
	/** The user as they were when the dialog opened. */
	user: User;
	onClose: () => void;
	onDone: () => void;
};

/** Deactivates a user, or reactivates one who is deactivated. It loads when it opens: most visits only read the page. */
export default function StatusDialog(props: UserDialogProps) {
	return props.user.status === "deactivated" ? (
		<ReactivateUser {...props} />
	) : (
		<DeactivateUser {...props} />
	);
}

/** Deactivates a user, or withdraws the invitation of one who never signed in. It lists the positions that stay theirs. */
function DeactivateUser({ title, user, onClose, onDone }: UserDialogProps) {
	const deactivate = useDeactivateUser(user.id);
	const { status, positions } = user;
	return (
		<ConfirmDialog
			title={title}
			text={
				status === "invited"
					? m.users_deactivateInvited()
					: m.users_deactivateText()
			}
			submitLabel={m.users_deactivate()}
			onConfirm={() => deactivate.mutateAsync(undefined, { onSuccess: onDone })}
			error={deactivate.error}
			onClose={onClose}
		>
			{positions.length > 0 && (
				<>
					<p>{m.users_deactivateKeeps()}</p>
					<ul className="list-none divide-y divide-border rounded-lg border border-border">
						{positions.map(({ assignmentId, position, unit, kind }) => (
							<li key={assignmentId} className="px-3 py-2">
								<span className="flex flex-wrap items-center gap-x-2 gap-y-1 font-semibold">
									{position.title}
									{kind === "acting" && (
										<Badge>{m.organization_acting()}</Badge>
									)}
								</span>
								<span className="block text-xs text-muted">{unit.name}</span>
							</li>
						))}
					</ul>
				</>
			)}
		</ConfirmDialog>
	);
}

/** Lets a deactivated user sign in again. */
function ReactivateUser({ title, user, onClose, onDone }: UserDialogProps) {
	const reactivate = useReactivateUser(user.id);
	return (
		<ConfirmDialog
			title={title}
			text={
				user.lastSignedInAt === null
					? m.users_reactivateInvited()
					: m.users_reactivateText()
			}
			submitLabel={m.users_reactivate()}
			danger={false}
			onConfirm={() => reactivate.mutateAsync(undefined, { onSuccess: onDone })}
			error={reactivate.error}
			onClose={onClose}
		/>
	);
}
