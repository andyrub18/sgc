import { useSuspenseQuery } from "@tanstack/react-query";
import { createFileRoute } from "@tanstack/react-router";
import PageError from "#/components/PageError";
import { BrandingForm } from "#/features/branding/BrandingForm";
import { brandingQuery, useUpdateBranding } from "#/features/branding/queries";
import { can, permissions } from "#/features/session/permissions";
import { useSignedInUser } from "#/features/session/use-signed-in-user";
import { m } from "#/paraglide/messages";

export const Route = createFileRoute("/_main/settings")({
	loader: ({ context }) => context.queryClient.ensureQueryData(brandingQuery),
	component: SettingsPage,
	errorComponent: PageError,
});

// Settings → Branding (E2). Everyone reads it; only a user with tenancy.branding.manage changes it, and the API checks that again.
function SettingsPage() {
	const user = useSignedInUser();
	const { data: branding } = useSuspenseQuery(brandingQuery);
	const save = useUpdateBranding();

	return (
		<div className="p-4 sm:p-6 md:p-8">
			<section
				aria-labelledby="branding-title"
				className="max-w-2xl rounded-xl border border-border bg-surf p-5 md:p-6"
			>
				<h2 id="branding-title" className="text-base font-bold text-text-col">
					{m.settings_brandingTitle()}
				</h2>
				<p className="mt-1 text-sm text-muted">{m.settings_brandingDesc()}</p>
				<BrandingForm
					// A save, or a reload after someone else's save, starts the form again from the stored branding.
					key={JSON.stringify([branding.displayName, branding.accentColor])}
					branding={branding}
					save={can(user, permissions.brandingManage) ? save : undefined}
				/>
			</section>
		</div>
	);
}
