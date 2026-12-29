import { useQuery } from "@tanstack/react-query";
import Badge from "#/components/Badge";
import ErrorNotice from "#/components/ErrorNotice";
import Skeleton from "#/components/Skeleton";
import { m } from "#/paraglide/messages";
import {
	type Permission,
	type PermissionGroup,
	permissionGroups,
} from "./permission-labels";
import { permissionsQuery } from "./queries";

type PermissionFieldProps = {
	/** The names of those chosen. */
	value: readonly string[];
	onChange: (value: string[]) => void;
};

/**
 * A role's permissions, to tick by module. Under one that's of no use without another, a note names the other while it's missing: nothing is
 * refused nor ticked for the user, whose role may be a step towards something else (project owner, 2026-12-28).
 */
export function PermissionField(props: PermissionFieldProps) {
	const catalog = useQuery(permissionsQuery);
	return (
		<fieldset className="grid min-w-0 gap-4">
			<legend className="mb-1.5 text-sm font-bold text-text-col">
				{m.roles_permissions()}
			</legend>
			{/* The rest of the form is there meanwhile. */}
			{catalog.data ? (
				<Choices
					{...props}
					// Those that every user holds are in no role.
					permissions={catalog.data.items.filter(
						({ reach }) => reach !== "everyUser",
					)}
				/>
			) : catalog.isError ? (
				<ErrorNotice
					error={catalog.error}
					onRetry={() => void catalog.refetch()}
				/>
			) : (
				<Skeleton className="h-96" />
			)}
		</fieldset>
	);
}

type ChoicesProps = PermissionFieldProps & {
	permissions: readonly Permission[];
};

function Choices({ permissions, value, onChange }: ChoicesProps) {
	const groups = permissionGroups(permissions);
	const labels = new Map(
		groups.flatMap((group) =>
			group.permissions.map(({ name, label }) => [name, label]),
		),
	);
	const toggle = (name: string) =>
		onChange(
			value.includes(name)
				? value.filter((other) => other !== name)
				: [...value, name],
		);
	return (
		<>
			<p className="text-xs text-muted">{m.roles_reachNote()}</p>
			{groups.map((group) => (
				<fieldset key={group.module} className="min-w-0">
					<legend className="mb-1.5 text-sm font-semibold text-muted">
						{group.label}
					</legend>
					<div className="divide-y divide-border rounded-lg border border-border">
						{group.permissions.map((permission) => {
							const { name, needs } = permission;
							const chosen = value.includes(name);
							return (
								<Choice
									key={name}
									permission={permission}
									chosen={chosen}
									onToggle={() => toggle(name)}
									missing={
										chosen && needs !== null && !value.includes(needs)
											? labels.get(needs)
											: undefined
									}
								/>
							);
						})}
					</div>
				</fieldset>
			))}
		</>
	);
}

type ChoiceProps = {
	permission: PermissionGroup["permissions"][number];
	chosen: boolean;
	onToggle: () => void;
	/** The label of the permission that this one, chosen, is of no use without. */
	missing: string | undefined;
};

function Choice({ permission, chosen, onToggle, missing }: ChoiceProps) {
	const { name, reach, label, description, needs } = permission;
	const texts = ["reach", "description", ...(needs === null ? [] : ["needs"])];
	return (
		<div className="relative flex gap-3 px-3 py-3">
			<input
				type="checkbox"
				id={name}
				aria-describedby={texts.map((text) => `${name}-${text}`).join(" ")}
				checked={chosen}
				onChange={onToggle}
				className="relative z-10 mt-0.5 size-4 shrink-0 cursor-pointer accent-accent-text focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text"
			/>
			<div className="min-w-0 text-sm text-text-col">
				<div className="flex flex-wrap items-center gap-x-2 gap-y-1">
					{/* It covers the row, under the box: a target large enough for a finger. */}
					<label
						htmlFor={name}
						className="min-w-0 cursor-pointer wrap-anywhere font-semibold after:absolute after:inset-0"
					>
						{label}
					</label>
					<span id={`${name}-reach`}>
						<Badge>
							{reach === "orgUnit" ? m.roles_byUnit() : m.roles_everywhere()}
						</Badge>
					</span>
				</div>
				<p id={`${name}-description`} className="mt-0.5 text-xs text-muted">
					{description}
				</p>
				{needs !== null && (
					// Always there, or a screen reader wouldn't read its first text.
					<div
						id={`${name}-needs`}
						role="status"
						className={missing ? "mt-1.5 text-xs font-semibold" : "sr-only"}
					>
						{missing && m.roles_needs({ permission: missing })}
					</div>
				)}
			</div>
		</div>
	);
}
