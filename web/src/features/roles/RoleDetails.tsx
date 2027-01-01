import { useSuspenseQuery } from "@tanstack/react-query";
import { lazy, Suspense } from "react";
import { BackLink } from "#/components/BackLink";
import { ItemTitle } from "#/components/ItemTitle";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { m } from "#/paraglide/messages";
import { PermissionList } from "./PermissionList";
import { permissionsQuery, roleQuery } from "./queries";
import { RoleHolders } from "./RoleHolders";

const RoleActions = lazy(() => import("./RoleActions"));

/** A role: its name, its description, what an administrator can do to it, the permissions it gives, and who has it: side by side on a wide screen. */
export function RoleDetails({ roleId }: { roleId: string }) {
	const { data: role } = useSuspenseQuery(roleQuery(roleId));
	const { data: catalog } = useSuspenseQuery(permissionsQuery);
	const canManage = can(useSignedInUser(), permissions.rolesManage);
	const given = catalog.items.filter(({ name }) =>
		role.permissions.includes(name),
	);
	return (
		<div className="grid max-w-4xl gap-6 p-4 sm:p-6 md:p-8 xl:max-w-7xl xl:grid-cols-2">
			<div className="xl:col-span-2">
				<BackLink to="/roles">{m.roles_all()}</BackLink>
				<ItemTitle>{role.name}</ItemTitle>
				{role.description !== "" && (
					<p className="mt-1 max-w-prose wrap-anywhere text-sm text-text-col">
						{role.description}
					</p>
				)}
				{canManage && (
					// As high as the buttons, so that the page doesn't move when they come.
					<Suspense fallback={<div className="mt-4 h-11" />}>
						<RoleActions role={role} />
					</Suspense>
				)}
			</div>
			<section
				aria-labelledby="role-permissions"
				className="grid min-w-0 content-start gap-3"
			>
				<h3 id="role-permissions" className="text-sm font-bold text-text-col">
					{m.roles_permissions()}
				</h3>
				{role.isBuiltIn && (
					<p className="max-w-prose text-sm text-text-col">
						{m.roles_builtInNote()}
					</p>
				)}
				{given.length === 0 ? (
					<p className="text-sm text-muted">{m.roles_noPermissionNote()}</p>
				) : (
					<>
						<p className="max-w-prose text-sm text-muted">
							{m.roles_reachNote()}
						</p>
						<PermissionList permissions={given} />
					</>
				)}
			</section>
			<RoleHolders role={role} />
		</div>
	);
}
