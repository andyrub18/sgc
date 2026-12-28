import { keepPreviousData, useInfiniteQuery } from "@tanstack/react-query";
import { Link, useNavigate } from "@tanstack/react-router";
import { UserPlus, Users } from "lucide-react";
import { lazy, Suspense, useEffect, useRef, useState } from "react";
import Avatar from "#/components/Avatar";
import Badge from "#/components/Badge";
import Button from "#/components/Button";
import EmptyState from "#/components/EmptyState";
import ErrorNotice from "#/components/ErrorNotice";
import Field from "#/components/Field";
import { selectClass } from "#/components/input";
import Modal from "#/components/Modal";
import Skeleton from "#/components/Skeleton";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { formatNumber } from "#/lib/format";
import { initials } from "#/lib/initials";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import { type UserListItem, usersQuery } from "./queries";
import { ResendInvitation } from "./ResendInvitation";
import { isUserFilter, type UserFilter, type UsersShown } from "./shown";
import { UserSearch } from "./UserSearch";
import { UserStatus } from "./UserStatus";

const InviteDialog = lazy(() => import("./InviteDialog"));

const filterLabels: Record<UserFilter, () => string> = {
	active: m.users_showActive,
	invited: m.users_showInvited,
	notSent: m.users_showNotSent,
	deactivated: m.users_showDeactivated,
};

/**
 * The organization's users, by name, 50 at a time. The address holds the search and the filter, so that the browser's Back, from a user's page,
 * comes back to the same list, with the pages that were loaded.
 */
export function UserList({ shown }: { shown: UsersShown }) {
	const navigate = useNavigate();
	const canManage = can(useSignedInUser(), permissions.usersManage);
	const [inviting, setInviting] = useState(false);
	const users = useInfiniteQuery({
		...usersQuery(shown),
		// The list stays while the next one loads.
		placeholderData: keepPreviousData,
	});
	const items = users.data?.pages.flatMap((page) => page.items) ?? [];

	// From the address as it is then: a search starts a moment after the typing, and the filter may have changed since.
	const show = (next: UsersShown) =>
		void navigate({
			to: "/users",
			search: (current) => ({ ...current, ...next }),
			replace: true,
		});

	// After "Show more", the reading goes on at the first of the new rows, unless the user went elsewhere meanwhile.
	const list = useRef<HTMLUListElement>(null);
	const more = useRef<HTMLButtonElement>(null);
	const firstNew = useRef<number | null>(null);
	useEffect(() => {
		if (firstNew.current === null || items.length <= firstNew.current) return;
		const row = list.current?.children[firstNew.current];
		firstNew.current = null;
		// The button is gone after the last page, and the focus with it.
		if (
			document.activeElement === more.current ||
			document.activeElement === document.body
		) {
			row?.querySelector("a")?.focus();
		}
	}, [items.length]);

	// What has the focus goes away once an email has left: the button that sends it again, or its whole row when only those emails show.
	const count = useRef<HTMLDivElement>(null);
	const focused = useRef<{ row: Element; index: number } | null>(null);
	useEffect(() => {
		if (focused.current === null || document.activeElement !== document.body) {
			return;
		}
		const { row, index } = focused.current;
		focused.current = null;
		const rows = [...(list.current?.children ?? [])];
		const next = row.isConnected ? row : (rows[index] ?? rows.at(-1));
		(next?.querySelector("a") ?? count.current)?.focus();
	});

	// With nothing to show meanwhile.
	const loading =
		users.isPending || (users.isPlaceholderData && items.length === 0);
	const total = formatNumber(items.length, getLocale());
	return (
		<div className="grid gap-4 p-4 sm:p-6 md:p-8">
			{canManage && (
				<div>
					<Button
						type="button"
						className="min-h-11"
						icon={<UserPlus size={16} aria-hidden="true" />}
						onClick={() => setInviting(true)}
					>
						{m.users_invite()}
					</Button>
				</div>
			)}
			<search className="grid max-w-3xl gap-4 sm:grid-cols-2">
				<UserSearch
					search={shown.search ?? ""}
					onSearch={(search) => show({ search })}
				/>
				<Field id="users-show" label={m.users_show()}>
					{() => (
						<select
							id="users-show"
							value={shown.show ?? ""}
							onChange={({ target: { value } }) =>
								show({ show: isUserFilter(value) ? value : undefined })
							}
							className={selectClass}
						>
							<option value="">{m.users_all()}</option>
							{Object.entries(filterLabels).map(([filter, label]) => (
								<option key={filter} value={filter}>
									{label()}
								</option>
							))}
						</select>
					)}
				</Field>
			</search>

			{/* Always there, or a screen reader wouldn't read its first text. */}
			<div
				ref={count}
				role="status"
				tabIndex={-1}
				className="text-sm text-muted outline-none"
			>
				{items.length > 0 ? (
					<p>
						{users.hasNextPage
							? m.users_countFirst({ count: total })
							: m.users_count({ count: total })}
					</p>
				) : (
					users.data &&
					!loading && <EmptyState icon={Users} title={m.users_none()} />
				)}
			</div>
			{items.length > 0 && (
				<ul
					ref={list}
					onFocus={({ currentTarget, target }) => {
						const index = [...currentTarget.children].findIndex((row) =>
							row.contains(target),
						);
						focused.current = { row: currentTarget.children[index], index };
					}}
					onBlur={() => {
						focused.current = null;
					}}
					aria-busy={users.isPlaceholderData}
					className={`list-none divide-y divide-border rounded-xl border border-border bg-surf ${users.isPlaceholderData ? "opacity-60" : ""}`}
				>
					{items.map((user) => (
						<UserRow key={user.id} user={user} canManage={canManage} />
					))}
				</ul>
			)}
			{loading && (
				<div className="grid gap-2" aria-hidden="true">
					{[0, 1, 2, 3, 4].map((row) => (
						<Skeleton key={row} className="h-16" />
					))}
				</div>
			)}
			{users.isError && (
				<ErrorNotice
					error={users.error}
					onRetry={() =>
						void (users.isFetchNextPageError
							? users.fetchNextPage()
							: users.refetch())
					}
				/>
			)}
			{users.hasNextPage && !users.isPlaceholderData && !users.isError && (
				<div>
					<Button
						ref={more}
						type="button"
						v="outline"
						className="min-h-11"
						// It stays enabled while the rows load, so that it keeps the focus.
						aria-disabled={users.isFetchingNextPage}
						onClick={() => {
							if (users.isFetchingNextPage) return;
							firstNew.current = items.length;
							void users.fetchNextPage();
						}}
					>
						{m.users_more()}
					</Button>
				</div>
			)}
			{inviting && (
				<Suspense
					fallback={
						<Modal title={m.users_invite()} onClose={() => setInviting(false)}>
							<Skeleton className="h-96" />
						</Modal>
					}
				>
					<InviteDialog
						onClose={() => setInviting(false)}
						// Their page shows where the email stands, and Back comes back to the list.
						onDone={(userId) => {
							setInviting(false);
							void navigate({ to: "/users/$userId", params: { userId } });
						}}
					/>
				</Suspense>
			)}
		</div>
	);
}

type UserRowProps = { user: UserListItem; canManage: boolean };

function UserRow({ user, canManage }: UserRowProps) {
	const { id, displayName, email, positions } = user;
	return (
		<li className="relative grid gap-x-4 gap-y-2 px-4 py-3 md:grid-cols-[3fr_2fr_3fr] md:items-center">
			<div className="flex min-w-0 items-center gap-3">
				{/* The initials repeat the name. */}
				<span aria-hidden="true">
					<Avatar av={initials(displayName)} sz={32} />
				</span>
				<div className="min-w-0">
					{/* The link covers the row: a target large enough for a finger. */}
					<Link
						to="/users/$userId"
						params={{ userId: id }}
						className="wrap-anywhere text-sm font-semibold text-accent-text outline-none after:absolute after:inset-0 after:rounded-xl hover:underline focus-visible:after:outline-2 focus-visible:after:-outline-offset-2 focus-visible:after:outline-accent-text"
					>
						{displayName}
					</Link>
					{/* The name of someone the identity provider gives none for is their address. */}
					{email !== null && email !== displayName && (
						<p className="wrap-anywhere text-xs text-muted">{email}</p>
					)}
				</div>
			</div>
			<div className="grid justify-items-start gap-2">
				<UserStatus user={user} />
				{canManage && <ResendInvitation user={user} inList />}
			</div>
			{positions.length === 0 ? (
				<p className="text-xs text-muted">{m.users_noPosition()}</p>
			) : (
				<ul className="grid min-w-0 list-none gap-1.5">
					{positions.map(({ assignmentId, position, unit, kind }) => (
						<li key={assignmentId} className="wrap-anywhere text-sm">
							<span className="flex flex-wrap items-center gap-x-2 gap-y-1 text-text-col">
								{position.title}
								{kind === "acting" && <Badge>{m.organization_acting()}</Badge>}
							</span>
							<span className="block text-xs text-muted">{unit.name}</span>
						</li>
					))}
				</ul>
			)}
		</li>
	);
}
