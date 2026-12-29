import { lazy, type ReactNode, Suspense } from "react";
import Skeleton from "#/components/Skeleton";
import { assignmentDates } from "#/features/organization/assignment-dates";
import { roleScope } from "./held-roles";
import type { RoleAssignment } from "./queries";

const NoEffect = lazy(() => import("./NoEffect"));

type AssignmentTermsProps = {
	assignment: RoleAssignment;
	/** What to say between where and when, such as what gives the role. */
	children?: ReactNode;
};

/** Where a role assignment counts, what it doesn't give there (ADR-0028), and from when to when. */
export function AssignmentTerms({
	assignment,
	children,
}: AssignmentTermsProps) {
	const { ineffectivePermissions, state, validFrom, validTo } = assignment;
	return (
		<>
			<p className="wrap-anywhere">{roleScope(assignment)}</p>
			{ineffectivePermissions.length > 0 && (
				<Suspense fallback={<Skeleton className="mt-0.5 h-4" />}>
					<NoEffect permissions={ineffectivePermissions} />
				</Suspense>
			)}
			{children}
			<p className="text-xs text-muted">
				{assignmentDates(
					{ startsAt: validFrom, endsAt: validTo },
					state === "future",
				)}
			</p>
		</>
	);
}
