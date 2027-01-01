import { useSuspenseQuery } from "@tanstack/react-query";
import { UserCheck, UserX } from "lucide-react";
import { lazy, Suspense, useState } from "react";
import Avatar from "#/components/Avatar";
import { BackLink } from "#/components/BackLink";
import Button from "#/components/Button";
import { ItemTitle } from "#/components/ItemTitle";
import { LazyDialog } from "#/components/LazyDialog";
import Skeleton from "#/components/Skeleton";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { formatDateTime } from "#/lib/format";
import { initials } from "#/lib/initials";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import { type Invitation, type User, userQuery } from "./queries";
import { ResendInvitation } from "./ResendInvitation";
import { UserPositions } from "./UserPositions";
import { UserStatus } from "./UserStatus";

const StatusDialog = lazy(() => import("./UserDialogs"));
const UserRoles = lazy(() => import("./UserRoles"));

/** A user: their status and what an administrator can do about it, their positions, and their roles for whoever may read those. */
export function UserDetails({ userId }: { userId: string }) {
	const { data: user } = useSuspenseQuery(userQuery(userId));
	const signedIn = useSignedInUser();
	return (
		<div className="grid max-w-4xl gap-6 p-4 sm:p-6 md:p-8">
			<div>
				<BackLink to="/users">{m.users_all()}</BackLink>
				<Summary user={user} />
				{can(signedIn, permissions.usersManage) && <Actions user={user} />}
			</div>
			<UserPositions userId={userId} />
			{can(signedIn, permissions.rolesRead) && (
				<Suspense fallback={<Skeleton className="h-24" />}>
					<UserRoles user={user} />
				</Suspense>
			)}
		</div>
	);
}

function Summary({ user }: { user: User }) {
	const { displayName, email, status, lastSignedInAt, invitation } = user;
	const sentence = invitation && invitationSentence(invitation);

	return (
		<>
			<div className="flex items-center gap-3">
				{/* The initials repeat the name. */}
				<span aria-hidden="true">
					<Avatar av={initials(displayName)} sz={44} />
				</span>
				<div className="min-w-0">
					<div className="flex flex-wrap items-center gap-x-3 gap-y-1">
						<ItemTitle>{displayName}</ItemTitle>
						<UserStatus user={user} />
					</div>
					{email !== null && email !== displayName && (
						<p className="mt-0.5 wrap-anywhere text-sm text-muted">{email}</p>
					)}
				</div>
			</div>
			<dl className="mt-4 grid grid-cols-[auto_1fr] gap-x-3 gap-y-2 text-sm">
				<dt className="text-muted">{m.users_lastSignIn()}</dt>
				<dd className="text-text-col">
					{lastSignedInAt === null
						? m.users_never()
						: formatDateTime(lastSignedInAt, getLocale(), "short")}
				</dd>
				{sentence && (
					<>
						<dt className="text-muted">{m.users_invitation()}</dt>
						{/* It changes by itself once the email has left. */}
						<dd className="wrap-anywhere text-text-col">
							<span role="status">{sentence}</span>
						</dd>
					</>
				)}
			</dl>
			{status === "deactivated" && (
				<p className="mt-4 max-w-prose text-sm text-text-col">
					{m.users_deactivatedNote()}
				</p>
			)}
		</>
	);
}

/** Sends the invitation again, and deactivates or reactivates. One's own account too: the API refuses it, and says why. */
function Actions({ user }: { user: User }) {
	// The user as they were when the dialog opened: their new status shows before it closes.
	const [changing, setChanging] = useState<User | null>(null);
	const close = () => setChanging(null);
	const deactivated = user.status === "deactivated";
	return (
		<div className="mt-4 flex flex-wrap items-start gap-2">
			{user.status === "invited" && <ResendInvitation user={user} />}
			<Button
				type="button"
				v="outline"
				className="min-h-11"
				icon={
					deactivated ? (
						<UserCheck size={16} aria-hidden="true" />
					) : (
						<UserX size={16} aria-hidden="true" />
					)
				}
				onClick={() => setChanging(user)}
			>
				{deactivated ? m.users_reactivate() : m.users_deactivate()}
			</Button>
			{changing && (
				<LazyDialog title={statusTitle(changing)} onClose={close} height="h-24">
					<StatusDialog
						title={statusTitle(changing)}
						user={changing}
						onClose={close}
						onDone={close}
					/>
				</LazyDialog>
			)}
		</div>
	);
}

const statusTitle = ({ status, displayName: name }: User) =>
	status === "deactivated"
		? m.users_reactivateTitle({ name })
		: m.users_deactivateTitle({ name });

/**
 * Where an invitation's email stands: sent, never "received", which SGC can't know. `null` for one asked for before SGC kept the dates:
 * SGC doesn't know whether it left (D9).
 */
function invitationSentence({
	state,
	requestedAt,
	emailSentAt,
}: Invitation): string | null {
	const at = (iso: string) => formatDateTime(iso, getLocale(), "short");
	if (emailSentAt !== null) return m.users_sentOn({ date: at(emailSentAt) });
	if (requestedAt === null) return null;
	return state === "sending"
		? m.users_sendingSince({ date: at(requestedAt) })
		: m.users_notSentSince({ date: at(requestedAt) });
}
