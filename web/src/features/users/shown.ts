import type { operations } from "#/api/schema";

type ListUsersParams = NonNullable<
	operations["ListUsers"]["parameters"]["query"]
>;

/** What the users list can be narrowed to, and what the API then filters by. `notSent`: the invited users whose invitation's email hasn't left (D9). */
export const userFilters = {
	active: { status: ["active"] },
	invited: { status: ["invited"] },
	notSent: { invitationSent: false },
	deactivated: { status: ["deactivated"] },
} satisfies Record<string, ListUsersParams>;

export type UserFilter = keyof typeof userFilters;

export const isUserFilter = (value: unknown): value is UserFilter =>
	typeof value === "string" && Object.hasOwn(userFilters, value);

/** Which users the list shows, all of them when it's empty. It's also the page's address. */
export type UsersShown = { search?: string; show?: UserFilter };

/**
 * What the address asks the list for. Its own module: a route reads its address in the first file that every page loads,
 * and would bring the queries there too.
 */
export const usersShown = ({
	search,
	show,
}: Record<string, unknown>): UsersShown => ({
	// A number typed in the address is read as one.
	search:
		typeof search === "string" || typeof search === "number"
			? String(search) || undefined
			: undefined,
	show: isUserFilter(show) ? show : undefined,
});
