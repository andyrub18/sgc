import { useQueryClient } from "@tanstack/react-query";
import { api, unwrap } from "#/api/client";
import { ApiError } from "#/api/errors";
import type { components } from "#/api/schema";
import { useChange } from "#/api/use-change";
import { startAssignment } from "#/features/organization/changes";
import {
	organizationKeys,
	positionQuery,
	unitsQuery,
} from "#/features/organization/queries";
import { roleKeys } from "#/features/roles/queries";
import { userKeys } from "./queries";

// What an administrator does to users. Apart from the queries, which pages without any of this load too, for their keys.

type InviteVariables = {
	person: components["schemas"]["InviteUserRequest"];
	/** The position they hold from now on, as their primary one, or `null` for none. */
	positionId: string | null;
	/** Their id, when the invitation went out before and only the position is missing. */
	invitedId: string | null;
};

/** What became of it: the user's id, or `null` when nobody was invited, and why the position was refused, or `null` when it wasn't. */
export type Invited = { userId: string | null; refusal: unknown };

/**
 * Invites a user (`POST /api/v1/users/invitations`), then gives them a position. The API does each on its own, so the invitation stays when the
 * position is refused: `refusal` says why, and the error is the invitation's alone. A position that the signed-in user can't give is refused
 * before any email goes out.
 */
export function useInviteUser() {
	const queryClient = useQueryClient();
	/** Throws what the API would answer. */
	const checkPosition = async (id: string) => {
		const [{ status, unit }, tree] = await Promise.all([
			queryClient.fetchQuery(positionQuery(id)),
			queryClient.fetchQuery(unitsQuery),
		]);
		if (status === "archived") {
			throw new ApiError(409, "organization.position.archived");
		}
		const itsUnit = tree.items.find((item) => item.id === unit.id);
		if (!itsUnit?.canManageAssignments) {
			throw new ApiError(403, "authorization.permission_missing");
		}
	};

	return useChange(
		async (variables: InviteVariables): Promise<Invited> => {
			const { person, positionId, invitedId } = variables;
			try {
				if (positionId !== null) await checkPosition(positionId);
			} catch (refusal) {
				return { userId: invitedId, refusal };
			}
			const userId =
				invitedId ??
				(await unwrap(api.POST("/api/v1/users/invitations", { body: person })))
					.id;
			try {
				if (positionId !== null) {
					await startAssignment(positionId, {
						userId,
						kind: "primary",
						replacePrimary: false,
					});
				}
			} catch (refusal) {
				return { userId, refusal };
			}
			return { userId, refusal: null };
		},
		[userKeys.all, organizationKeys.all],
	);
}

/** Sends a new link to a user who hasn't signed in yet (`POST /api/v1/users/{id}/invitation/resend`). */
export const useResendInvitation = (id: string) =>
	useChange(
		() =>
			unwrap(
				api.POST("/api/v1/users/{id}/invitation/resend", {
					params: { path: { id } },
				}),
			),
		[userKeys.all],
	);

// The org chart says which of its holders are deactivated, and so does the page of a role.

/** Ends a user's sessions and keeps them out, or withdraws their invitation (`POST /api/v1/users/{id}/deactivate`). Their positions and roles stay. */
export const useDeactivateUser = (id: string) =>
	useChange(
		() =>
			unwrap(
				api.POST("/api/v1/users/{id}/deactivate", { params: { path: { id } } }),
			),
		[userKeys.all, organizationKeys.all, roleKeys.holders()],
	);

/** Lets a deactivated user sign in again (`POST /api/v1/users/{id}/reactivate`): invited again, if they never did. */
export const useReactivateUser = (id: string) =>
	useChange(
		() =>
			unwrap(
				api.POST("/api/v1/users/{id}/reactivate", { params: { path: { id } } }),
			),
		[userKeys.all, organizationKeys.all, roleKeys.holders()],
	);
