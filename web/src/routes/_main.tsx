import { useSuspenseQuery } from "@tanstack/react-query";
import {
	createFileRoute,
	type ErrorComponentProps,
	Outlet,
	redirect,
	useRouter,
} from "@tanstack/react-router";
import { AlertCircle } from "lucide-react";
import { type CSSProperties, useEffect, useRef, useState } from "react";
import { errorMessage } from "#/api/error-messages";
import { loadErrorMessages } from "#/api/load-error-messages";
import Footer from "#/components/Footer";
import ProductTour from "#/components/ProductTour";
import Sidebar from "#/components/SideBar";
import TopBar from "#/components/TopBar";
import { can } from "#/features/session/permissions";
import {
	addressInSavedLanguage,
	useSavedTheme,
} from "#/features/session/preferences";
import {
	currentUserQuery,
	useUpdatePreferences,
} from "#/features/session/queries";
import { accentPalette, accentVariables } from "#/lib/accent-palette";
import { assignLocation } from "#/lib/navigate";
import { useDocumentTitle } from "#/lib/use-document-title";
import { m } from "#/paraglide/messages";

// The shell is for signed-in users (ADR-0006). An anonymous visitor goes to the landing page, whose Sign in button
// comes back to the page they asked for.
export const Route = createFileRoute("/_main")({
	beforeLoad: async ({ context, location }) => {
		const user = await context.queryClient.ensureQueryData(currentUserQuery);
		if (!user) {
			throw redirect({ to: "/", search: { redirect: location.href } });
		}
		// The language the user saved wins over the page's: the page loads again in it. Until the browser leaves,
		// the route stays pending, so the shell never shows in the other language.
		const address = addressInSavedLanguage(user);
		if (address !== undefined) {
			assignLocation(address);
			await new Promise<never>(() => {});
		}
		// For the pages' own guards (`requirePermission`).
		return { user };
	},
	component: AuthenticatedLayout,
	errorComponent: SessionError,
});

function AuthenticatedLayout() {
	// The guard loaded the user, so this doesn't suspend.
	const { data: user } = useSuspenseQuery(currentUserQuery);
	const router = useRouter();
	const preferences = useUpdatePreferences();
	const [sideBarOpen, setSideBarOpen] = useState(false);
	// The tour opens by itself until the user has finished or skipped it once.
	const [tourOpen, setTourOpen] = useState(user?.tourCompleted === false);
	useSavedTheme(user);

	// Once the shell shows, before anyone needs them. After a deployment, a page that asks for a file of the build before it reloads
	// (`reloadOnStaleChunk`): asked for with the first error, this one would cost the user the form they were filling in.
	useEffect(() => {
		void loadErrorMessages();
	}, []);

	// While the app is open, the session can end (it expired, or the user signed out in another tab), and what the user may do can change: they
	// changed a role they hold, or someone else did. The user query notices when it refetches, as it does when the window regains focus.
	// The guards then run again: the session's sends the user to the landing page, and a page's says that access is denied (E9).
	const rights = user?.permissions.join();
	const checked = useRef(rights);
	useEffect(() => {
		if (checked.current === rights) return;
		checked.current = rights;
		router.invalidate();
	}, [rights, router]);

	if (user === null) return null;

	// The organization's accent colors the whole shell, the tour included (G7). A branding change reloads the user, so it shows at once.
	const palette = accentPalette(user.tenant.accentColor);

	// Saved once, so it doesn't open by itself again. If saving fails, it opens again on the next visit.
	const handleTourClose = () => {
		setTourOpen(false);
		if (!user.tourCompleted) preferences.mutate({ tourCompleted: true });
	};

	return (
		<div
			className={palette ? "tenant-accent flex h-screen" : "flex h-screen"}
			style={palette && (accentVariables(palette) as CSSProperties)}
		>
			<Sidebar
				user={user}
				open={sideBarOpen}
				onClose={() => setSideBarOpen(false)}
			/>
			{/* `min-w-0`: never wider than the screen, whatever the page's title or its content. */}
			<div className="flex min-w-0 flex-1 flex-col">
				<TopBar
					onMenuOpen={() => setSideBarOpen(true)}
					onTourOpen={() => setTourOpen(true)}
				/>
				<main className="flex-1 overflow-auto">
					<Outlet /> {/* child routes render here */}
				</main>
				<Footer />
			</div>
			<ProductTour
				open={tourOpen}
				onClose={handleTourClose}
				can={(permission) => can(user, permission)}
			/>
		</div>
	);
}

// The session couldn't be loaded: the server is unreachable or failed, or the organization doesn't exist.
function SessionError({ error }: ErrorComponentProps) {
	const router = useRouter();
	useDocumentTitle(m.session_error_title());

	return (
		<main className="min-h-screen flex items-center justify-center p-6 bg-surf2">
			<div
				role="alert"
				className="w-full max-w-sm rounded-xl border border-border bg-surf p-6 text-center"
			>
				<AlertCircle
					size={28}
					aria-hidden="true"
					className="mx-auto mb-3 text-red-text"
				/>
				<h1 className="mb-1 text-base font-bold text-text-col">
					{m.session_error_title()}
				</h1>
				<p className="mb-5 text-sm text-muted">{errorMessage(error)}</p>
				<button
					type="button"
					onClick={() => router.invalidate()}
					className="min-h-11 rounded-lg border border-border bg-surf2 px-4 text-sm font-bold text-text-col hover:border-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text cursor-pointer"
				>
					{m.c_retry()}
				</button>
			</div>
		</main>
	);
}
