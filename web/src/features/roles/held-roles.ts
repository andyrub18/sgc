import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import type { RoleAssignment } from "./queries";

/** A position that gives its holder the roles assigned to it. */
type GivingPosition = { id: string; title: string };

/** A role a user has or will have, and the position that gives it, or `null` when it's assigned to the user themselves. */
export type HeldRole = {
	assignment: RoleAssignment;
	position: GivingPosition | null;
};

export type HeldRoles = {
	/** Those that count now, then those that start later, each by name. */
	held: HeldRole[];
	/** Those the user had themselves, the last ended first. A position's past roles say nothing of its holder. */
	past: HeldRole[];
};

/** The roles of a user: their own (`direct`), and those of each position they hold now. */
export function heldRoles(
	direct: readonly RoleAssignment[],
	positions: readonly {
		position: GivingPosition;
		assignments: readonly RoleAssignment[];
	}[],
): HeldRoles {
	const { compare } = new Intl.Collator(getLocale());
	const all = [
		...direct.map((assignment) => ({ assignment, position: null })),
		...positions.flatMap(({ position, assignments }) =>
			assignments.map((assignment) => ({ assignment, position })),
		),
	];
	const inState = (state: RoleAssignment["state"]) =>
		all
			.filter(({ assignment }) => assignment.state === state)
			.sort((a, b) => compare(a.assignment.role.name, b.assignment.role.name));

	const endOf = ({ assignment }: HeldRole) =>
		Date.parse(assignment.validTo ?? "");
	return {
		held: [...inState("current"), ...inState("future")],
		past: inState("past")
			.filter(({ position }) => position === null)
			.sort((a, b) => endOf(b) - endOf(a)),
	};
}

/** Where a role counts: the whole organization, or a unit with or without its sub-units. */
export function roleScope({
	unit,
	includeSubUnits,
}: Pick<RoleAssignment, "unit" | "includeSubUnits">): string {
	if (unit === null) return m.roles_everywhere();
	return includeSubUnits
		? m.roles_inUnitAndBelow({ unit: unit.name })
		: m.roles_inUnit({ unit: unit.name });
}
