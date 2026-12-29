import { useForm } from "@tanstack/react-form";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useId } from "react";
import { fieldErrors, firstCode } from "#/api/form-errors";
import ConfirmDialog from "#/components/ConfirmDialog";
import DateTimeField from "#/components/DateTimeField";
import DialogForm from "#/components/DialogForm";
import Modal from "#/components/Modal";
import type { PickerOption } from "#/components/Picker";
import RadioField from "#/components/RadioField";
import { positionRolesQuery } from "#/features/roles/queries";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { UserPicker } from "#/features/users/UserPicker";
import { formatDateTime } from "#/lib/format";
import { m } from "#/paraglide/messages";
import { getLocale } from "#/paraglide/runtime";
import type { DialogProps } from "./actions";
import { assignmentDates } from "./assignment-dates";
import { primariesDuring } from "./assignments";
import { useEndAssignment, useStartAssignment } from "./changes";
import {
	type AssignmentFields,
	type OrgPosition,
	type OrgUnitTree,
	type PositionHolder,
	userAssignmentsQuery,
} from "./queries";
import { instantSchema } from "./schemas";

type AssignmentValues = {
	userId: PickerOption | null;
	kind: AssignmentFields["kind"];
	/** Now with `null`. */
	startsAt: string | null;
	/** No end with `null`. */
	endsAt: string | null;
	/** The primary assignment that the user agreed to end, for this one to replace it. */
	replaces: string | null;
};

const newAssignment: AssignmentValues = {
	userId: null,
	kind: "primary",
	startsAt: null,
	endsAt: null,
	replaces: null,
};

/** The refusals that are about one field, not about the whole form. */
const fieldOf = {
	"organization.assignment.user_not_found": "userId",
	"organization.assignment.user_deactivated": "userId",
	"organization.assignment.already_holder": "userId",
	"organization.assignment.end_not_after_start": "endsAt",
};

/** Gives the position to someone. When they already have a primary assignment, it says which, and offers to end it. */
export function Assign({
	title,
	position,
	tree,
	onClose,
	onDone,
}: DialogProps & { position: OrgPosition }) {
	const queryClient = useQueryClient();
	const start = useStartAssignment(position.id);
	const form = useForm({
		defaultValues: newAssignment,
		canSubmitWhenInvalid: true,
		validators: {
			onSubmitAsync: async ({
				value: { userId: person, kind, startsAt, endsAt, replaces },
			}) => {
				// Its field has said that it's missing.
				if (person === null) return undefined;
				// The user agreed to end one assignment. After another choice of person or dates, it may be a different one that is in the way.
				const { replaceable } = primariesDuring(
					queryClient.getQueryData(userAssignmentsQuery(person.id).queryKey)
						?.items ?? [],
					startsAt,
					endsAt,
				);
				try {
					await start.mutateAsync(
						{
							userId: person.id,
							kind,
							startsAt,
							endsAt,
							replacePrimary:
								kind === "primary" &&
								replaceable !== null &&
								replaceable.id === replaces,
						},
						{ onSuccess: () => onDone() },
					);
					return undefined;
				} catch (error) {
					return fieldErrors(error, fieldOf);
				}
			},
		},
	});

	return (
		<Modal title={title} onClose={onClose}>
			<DialogForm
				onSubmit={form.handleSubmit}
				error={fieldErrors(start.error, fieldOf) ? null : start.error}
				submitLabel={m.organization_assignSubmit()}
				onCancel={onClose}
			>
				<form.Field
					name="userId"
					validators={{
						onSubmit: ({ value }) =>
							value === null ? "validation.required" : undefined,
					}}
				>
					{(field) => (
						<UserPicker
							id="assignment-user"
							label={m.organization_person()}
							error={firstCode(field.state.meta.errors)}
							value={field.state.value}
							onChange={field.handleChange}
						/>
					)}
				</form.Field>
				<form.Field name="kind">
					{(field) => (
						<RadioField
							name="assignment-kind"
							label={m.organization_kind()}
							options={[
								{
									value: "primary",
									label: m.organization_primary(),
									detail: m.organization_primaryHint(),
								},
								{
									value: "acting",
									label: m.organization_acting(),
									detail: m.organization_actingHint(),
								},
							]}
							value={field.state.value}
							onChange={field.handleChange}
						/>
					)}
				</form.Field>
				<form.Field name="startsAt" validators={{ onSubmit: instantSchema }}>
					{(field) => (
						<DateTimeField
							id="assignment-start"
							label={m.organization_starts()}
							hint={m.organization_startsHint()}
							error={firstCode(field.state.meta.errors)}
							value={field.state.value}
							onChange={field.handleChange}
						/>
					)}
				</form.Field>
				<form.Field name="endsAt" validators={{ onSubmit: instantSchema }}>
					{(field) => (
						<DateTimeField
							id="assignment-end"
							label={m.organization_ends()}
							hint={m.organization_endsHint()}
							error={firstCode(field.state.meta.errors)}
							value={field.state.value}
							onChange={field.handleChange}
						/>
					)}
				</form.Field>
				<form.Subscribe selector={({ values }) => values}>
					{(values) => (
						<PrimaryHeld
							values={values}
							tree={tree}
							onReplace={(id) => form.setFieldValue("replaces", id)}
						/>
					)}
				</form.Subscribe>
				<RolesGiven positionId={position.id} />
			</DialogForm>
		</Modal>
	);
}

type PrimaryHeldProps = {
	values: AssignmentValues;
	tree: OrgUnitTree;
	/** Agrees to end this assignment, or no longer with `null`. */
	onReplace: (assignmentId: string | null) => void;
};

/** The person's primary assignment during the new one, if any, and what to do about it: end it, where the user may, or choose otherwise. */
function PrimaryHeld({
	values: { userId: person, kind, startsAt, endsAt, replaces },
	tree,
	onReplace,
}: PrimaryHeldProps) {
	const asked = person !== null && kind === "primary";
	const { data } = useQuery({
		...userAssignmentsQuery(person?.id ?? ""),
		enabled: asked,
	});
	const { held, replaceable } = primariesDuring(
		asked ? (data?.items ?? []) : [],
		startsAt,
		endsAt,
	);
	// The API asks for the permission on the unit of the assignment that ends too.
	const mayEnd = tree.items.some(
		({ id, canManageAssignments }) =>
			id === replaceable?.unit.id && canManageAssignments,
	);

	return (
		<div className={held.length > 0 ? "grid gap-1" : "sr-only"}>
			{/* Always there, or a screen reader wouldn't read its first text. */}
			<div
				role="status"
				className="grid gap-2 wrap-anywhere text-sm text-text-col"
			>
				{held.length > 0 && (
					<>
						<p>{m.organization_hasPrimary({ name: person?.label ?? "" })}</p>
						<ul className="list-none divide-y divide-border rounded-lg border border-border">
							{held.map((other) => (
								<li key={other.id} className="px-3 py-2">
									<span className="font-semibold">{other.position.title}</span>
									<span className="block text-xs text-muted">
										{other.unit.name}
									</span>
									<span className="block text-xs text-muted">
										{assignmentDates(other, other.state === "future")}
									</span>
								</li>
							))}
						</ul>
						{replaceable === null ? (
							<p>{m.organization_replaceNever()}</p>
						) : (
							!mayEnd && <p>{m.organization_replaceOther()}</p>
						)}
					</>
				)}
			</div>
			{replaceable && mayEnd && (
				<label className="flex min-h-11 cursor-pointer items-center gap-3 text-sm text-text-col">
					<input
						type="checkbox"
						checked={replaces === replaceable.id}
						onChange={(event) =>
							onReplace(event.target.checked ? replaceable.id : null)
						}
						className="size-4 shrink-0 cursor-pointer accent-accent-text focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text"
					/>
					<span className="min-w-0 wrap-anywhere">
						{m.organization_replace({ position: replaceable.position.title })}
					</span>
				</label>
			)}
		</div>
	);
}

/** What the position gives its holders: roles, whose names show to whoever may read them. */
function RolesGiven({ positionId }: { positionId: string }) {
	const { data } = useQuery({
		...positionRolesQuery(positionId),
		enabled: can(useSignedInUser(), permissions.rolesRead),
	});
	const roles =
		data &&
		[
			...new Set(
				data.items
					.filter(({ state }) => state !== "past")
					.map(({ role }) => role.name),
			),
		].sort(new Intl.Collator(getLocale()).compare);
	return (
		<div className="grid gap-1 rounded-lg bg-surf2 px-3 py-2 text-sm text-text-col">
			<p>{m.organization_givesRoles()}</p>
			{roles && (
				<p className="wrap-anywhere">
					{roles.length > 0
						? m.organization_rolesGiven({ roles: roles.join(", ") })
						: m.organization_noRoles()}
				</p>
			)}
		</div>
	);
}

type HolderDialogProps = DialogProps & { holder: PositionHolder };

/** The refusals about the end, which the field shows. */
const endErrors = {
	"organization.assignment.end_not_after_start": "endsAt",
	"organization.assignment.end_after_current": "endsAt",
};

/** Ends an assignment that has started: now, or later, but before the end it has. */
export function EndAssignment({
	title,
	holder,
	onClose,
	onDone,
}: HolderDialogProps) {
	const end = useEndAssignment(holder.assignmentId);
	const textId = useId();
	const form = useForm({
		defaultValues: { endsAt: null as string | null },
		canSubmitWhenInvalid: true,
		validators: {
			onSubmitAsync: async ({ value: { endsAt } }) => {
				try {
					await end.mutateAsync(endsAt, { onSuccess: () => onDone() });
					return undefined;
				} catch (error) {
					return fieldErrors(error, endErrors);
				}
			},
		},
	});

	return (
		<Modal title={title} describedBy={textId} onClose={onClose}>
			<DialogForm
				onSubmit={form.handleSubmit}
				error={fieldErrors(end.error, endErrors) ? null : end.error}
				submitLabel={m.organization_end()}
				danger
				onCancel={onClose}
			>
				<p id={textId} className="wrap-anywhere text-sm text-text-col">
					{m.organization_endText({ name: holder.user.displayName })}
				</p>
				<form.Field name="endsAt" validators={{ onSubmit: instantSchema }}>
					{(field) => (
						<DateTimeField
							id="assignment-end"
							label={m.organization_ends()}
							hint={
								holder.endsAt === null
									? m.organization_endHint()
									: m.organization_endPlannedHint({
											end: formatDateTime(holder.endsAt, getLocale(), "short"),
										})
							}
							error={firstCode(field.state.meta.errors)}
							value={field.state.value}
							onChange={field.handleChange}
						/>
					)}
				</form.Field>
			</DialogForm>
		</Modal>
	);
}

/** Withdraws an assignment that hasn't started yet. */
export function WithdrawAssignment({
	title,
	holder,
	onClose,
	onDone,
}: HolderDialogProps) {
	const end = useEndAssignment(holder.assignmentId);
	return (
		<ConfirmDialog
			title={title}
			text={m.organization_withdrawText({ name: holder.user.displayName })}
			submitLabel={m.organization_withdraw()}
			onConfirm={() => end.mutateAsync(null, { onSuccess: () => onDone() })}
			error={end.error}
			onClose={onClose}
		/>
	);
}
