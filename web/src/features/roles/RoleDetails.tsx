import { useSuspenseQuery } from "@tanstack/react-query";
import { BackLink } from "#/components/BackLink";
import { ItemTitle } from "#/components/ItemTitle";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { m } from "#/paraglide/messages";
import { PermissionList } from "./PermissionList";
import { permissionsQuery, roleQuery } from "./queries";
import { RoleActions } from "./RoleActions";

/** A role: its name, its description, what an administrator can do to it, and the permissions it gives. */
export function RoleDetails({ roleId }: { roleId: string }) {
	const { data: role } = useSuspenseQuery(roleQuery(roleId));
	const { data: catalog } = useSuspenseQuery(permissionsQuery);
	const canManage = can(useSignedInUser(), permissions.rolesManage);
	const given = catalog.items.filter(({ name }) =>
		role.permissions.includes(name),
	);
	return (
		<div className="grid max-w-4xl gap-6 p-4 sm:p-6 md:p-8">
			<div>
				<BackLink to="/roles">{m.roles_all()}</BackLink>
				<ItemTitle>{role.name}</ItemTitle>
				{role.description !== "" && (
					<p className="mt-1 max-w-prose wrap-anywhere text-sm text-text-col">
						{role.description}
					</p>
				)}
				{canManage && <RoleActions role={role} />}
			</div>
			<section aria-labelledby="role-permissions" className="grid gap-3">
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
		</div>
	);
}
