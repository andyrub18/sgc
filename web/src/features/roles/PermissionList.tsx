import Badge from "#/components/Badge";
import { m } from "#/paraglide/messages";
import { type Permission, permissionGroups } from "./permission-labels";

/** Permissions by module, each with what it allows and whether it can be limited to a unit. */
export function PermissionList({
	permissions,
}: {
	permissions: readonly Permission[];
}) {
	return (
		<div className="grid gap-5">
			{permissionGroups(permissions).map((group) => (
				<section
					key={group.module}
					aria-labelledby={`permissions-${group.module}`}
					className="grid gap-2"
				>
					<h4
						id={`permissions-${group.module}`}
						className="text-sm font-semibold text-muted"
					>
						{group.label}
					</h4>
					<ul className="list-none divide-y divide-border rounded-xl border border-border bg-surf">
						{group.permissions.map(({ name, reach, label, description }) => (
							<li key={name} className="px-4 py-3 text-sm text-text-col">
								<div className="flex flex-wrap items-center gap-x-2 gap-y-1">
									<span className="min-w-0 wrap-anywhere font-semibold">
										{label}
									</span>
									<Badge>
										{reach === "orgUnit"
											? m.roles_byUnit()
											: m.roles_everywhere()}
									</Badge>
								</div>
								{description !== null && (
									<p className="mt-0.5 max-w-prose text-muted">{description}</p>
								)}
							</li>
						))}
					</ul>
				</section>
			))}
		</div>
	);
}
