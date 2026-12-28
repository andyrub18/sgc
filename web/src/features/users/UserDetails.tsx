import { useSuspenseQuery } from "@tanstack/react-query";
import { Link, useCanGoBack } from "@tanstack/react-router";
import { ChevronLeft, UserCheck, UserX } from "lucide-react";
import { useEffect, useRef, useState } from "react";
import Avatar from "#/components/Avatar";
import Button from "#/components/Button";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { formatDateTime } from "#/lib/format";
import { initials } from "#/lib/initials";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import { type Invitation, type User, userQuery } from "./queries";
import { ResendInvitation } from "./ResendInvitation";
import { DeactivateUser, ReactivateUser } from "./UserDialogs";
import { UserPositions } from "./UserPositions";
import { UserRoles } from "./UserRoles";
import { UserStatus } from "./UserStatus";

/** A user: their status and what an administrator can do about it, their positions, and their roles for whoever may read those. */
export function UserDetails({ userId }: { userId: string }) {
	const { data: user } = useSuspenseQuery(userQuery(userId));
	const signedIn = useSignedInUser();
	return (
		<div className="grid max-w-4xl gap-6 p-4 sm:p-6 md:p-8">
			<div>
				<Link
					to="/users"
					className="-ms-1 mb-2 inline-flex min-h-11 items-center gap-1 rounded-lg pe-2 text-sm font-semibold text-accent-text hover:underline focus-visible:outline-2 focus-visible:outline-accent-text"
				>
					<ChevronLeft size={16} aria-hidden="true" />
					{m.users_all()}
				</Link>
				<Summary user={user} />
				{can(signedIn, permissions.usersManage) && <Actions user={user} />}
			</div>
			<UserPositions userId={userId} />
			{can(signedIn, permissions.rolesRead) && <UserRoles user={user} />}
		</div>
	);
}

function Summary({ user }: { user: User }) {
	const { displayName, email, status, lastSignedInAt, invitation } = user;
	const sentence = invitation && invitationSentence(invitation);

	// The link or the dialog that led here is gone, and the focus with it: a screen reader reads the name instead.
	const title = useRef<HTMLHeadingElement>(null);
	const fromSgc = useCanGoBack();
	useEffect(() => {
		if (fromSgc && document.activeElement === document.body) {
			title.current?.focus({ preventScroll: true });
		}
	}, [fromSgc]);

	return (
		<>
			<div className="flex items-center gap-3">
				{/* The initials repeat the name. */}
				<span aria-hidden="true">
					<Avatar av={initials(displayName)} sz={44} />
				</span>
				<div className="min-w-0">
					<div className="flex flex-wrap items-center gap-x-3 gap-y-1">
						<h2
							ref={title}
							tabIndex={-1}
							className="min-w-0 wrap-anywhere text-xl font-black tracking-tight text-text-col outline-none"
						>
							{displayName}
						</h2>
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
	const Dialog =
		changing?.status === "deactivated" ? ReactivateUser : DeactivateUser;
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
			{changing && <Dialog user={changing} onClose={close} onDone={close} />}
		</div>
	);
}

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
