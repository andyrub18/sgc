import { Send } from "lucide-react";
import { useState } from "react";
import { errorMessage } from "#/api/error-messages";
import Button from "#/components/Button";
import { m } from "#/paraglide/messages";
import { useResendInvitation } from "./changes";
import type { UserListItem } from "./queries";

type ResendInvitationProps = {
	user: Pick<UserListItem, "id" | "displayName" | "invitation">;
	/** In the list, only an invitation whose email didn't leave has the button. */
	inList?: boolean;
};

/** Sends an invited user their invitation again, and says why when it can't. Not while an email is on its way: they would get two. */
export function ResendInvitation({
	user: { id, displayName, invitation },
	inList = false,
}: ResendInvitationProps) {
	const resend = useResendInvitation(id);
	// From the click itself. The mutation says it's pending a moment later, and a double click would send two emails.
	const [asked, setAsked] = useState(false);
	const sending = invitation?.state === "sending";
	// After a click, the list keeps the button while the email is on its way: gone, it would take the focus with it.
	if (
		inList &&
		invitation?.state !== "notSent" &&
		!(sending && !resend.isIdle)
	) {
		return null;
	}

	const busy = sending || asked;
	return (
		// Over the link that covers the list's row.
		<div className="relative grid justify-items-start gap-1">
			<Button
				type="button"
				v="outline"
				className="min-h-11 aria-disabled:cursor-default aria-disabled:opacity-60"
				icon={<Send size={16} aria-hidden="true" />}
				aria-label={
					inList ? m.users_resendTo({ name: displayName }) : undefined
				}
				aria-disabled={busy}
				onClick={() => {
					if (busy) return;
					setAsked(true);
					resend.mutate(undefined, { onSettled: () => setAsked(false) });
				}}
			>
				{m.users_resend()}
			</Button>
			{resend.error && (
				<p role="alert" className="text-sm text-red-text">
					{errorMessage(resend.error)}
				</p>
			)}
			{/* A user's page says it next to the button. The list has only a mark, which a screen reader wouldn't read. */}
			{inList && (
				<span role="status" className="sr-only">
					{sending && m.users_sending()}
				</span>
			)}
		</div>
	);
}
