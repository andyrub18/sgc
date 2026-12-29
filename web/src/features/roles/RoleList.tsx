import { useQuery } from "@tanstack/react-query";
import { Link, useNavigate } from "@tanstack/react-router";
import { Plus } from "lucide-react";
import { useState } from "react";
import Button from "#/components/Button";
import ErrorNotice from "#/components/ErrorNotice";
import { rowLink } from "#/components/row-link";
import Skeleton from "#/components/Skeleton";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { formatNumber } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import { type Role, rolesQuery } from "./queries";
import { RoleEditor } from "./RoleEditor";

/** The organization's roles, by name, each with what it's for and how many permissions it gives. */
export function RoleList() {
	const roles = useQuery(rolesQuery);
	const navigate = useNavigate();
	const canManage = can(useSignedInUser(), permissions.rolesManage);
	const [creating, setCreating] = useState(false);
	return (
		<div className="grid max-w-4xl gap-4 p-4 sm:p-6 md:p-8">
			{canManage && (
				<div>
					<Button
						type="button"
						className="min-h-11"
						icon={<Plus size={16} aria-hidden="true" />}
						onClick={() => setCreating(true)}
					>
						{m.roles_create()}
					</Button>
				</div>
			)}
			{roles.isError ? (
				<ErrorNotice error={roles.error} onRetry={() => void roles.refetch()} />
			) : roles.isPending ? (
				<div className="grid gap-2" aria-hidden="true">
					{[0, 1, 2, 3, 4].map((row) => (
						<Skeleton key={row} className="h-16" />
					))}
				</div>
			) : (
				<ul className="list-none divide-y divide-border rounded-xl border border-border bg-surf">
					{roles.data.map((role) => (
						<li
							key={role.id}
							className="relative grid gap-x-6 gap-y-1 px-4 py-3 sm:grid-cols-[1fr_auto] sm:items-center"
						>
							<div className="min-w-0">
								<Link
									to="/roles/$roleId"
									params={{ roleId: role.id }}
									className={rowLink}
								>
									{role.name}
								</Link>
								{role.description !== "" && (
									<p className="max-w-prose wrap-anywhere text-sm text-text-col">
										{role.description}
									</p>
								)}
							</div>
							<p className="text-xs text-muted">{permissionCount(role)}</p>
						</li>
					))}
				</ul>
			)}
			{creating && (
				<RoleEditor
					title={m.roles_create()}
					initial={null}
					onClose={() => setCreating(false)}
					// Its page shows what it gives, and Back comes back to the list.
					onDone={(roleId) => {
						setCreating(false);
						void navigate({ to: "/roles/$roleId", params: { roleId } });
					}}
				/>
			)}
		</div>
	);
}

function permissionCount({ isBuiltIn, permissions }: Role): string {
	if (isBuiltIn) return m.roles_everyPermission();
	if (permissions.length === 0) return m.roles_noPermission();
	return m.roles_permissionCount({
		count: formatNumber(permissions.length, getLocale()),
	});
}
