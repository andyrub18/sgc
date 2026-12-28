import Badge from "#/components/Badge";
import { m } from "#/paraglide/messages";
import type { UserListItem } from "./queries";

/** A user's status, and what to know of an invitation whose email hasn't left. */
export function UserStatus({
	user: { status, invitation },
}: {
	user: Pick<UserListItem, "status" | "invitation">;
}) {
	return (
		<span className="flex flex-wrap gap-1.5">
			{status === "active" && <Badge>{m.users_active()}</Badge>}
			{status === "invited" && <Badge tone="amber">{m.users_invited()}</Badge>}
			{status === "deactivated" && (
				<Badge tone="red">{m.organization_deactivated()}</Badge>
			)}
			{invitation?.state === "sending" && <Badge>{m.users_sending()}</Badge>}
			{invitation?.state === "notSent" && (
				<Badge tone="red">{m.users_notSent()}</Badge>
			)}
		</span>
	);
}
