import { createFileRoute, redirect } from "@tanstack/react-router";
import { CheckCircle, MapPin, Shield } from "lucide-react";
import { signInUrl } from "#/api/client";
import { LanguageSwitcher } from "#/components/language-switcher";
import { ModeToggle } from "#/components/mode-toggle";
import { currentUserQuery } from "#/features/session/queries";
import { signInErrorMessage } from "#/features/session/sign-in-errors";
import { useDocumentTitle } from "#/lib/use-document-title";
import { m } from "#/paraglide/messages";
import { localizeHref } from "#/paraglide/runtime";

type LandingSearch = {
	/** The page an anonymous visitor asked for (`_main`'s guard), where signing in comes back to. */
	redirect?: string;
	/** Why the backend refused a sign-in, as an error code: `identity.user.not_invited` (D4) or `identity.user.deactivated`. */
	error?: string;
};

// A path on this site: `//host` and `/\host` are other sites to a browser. The BFF checks the return URL too (D2).
function isLocalPath(value: string): boolean {
	return value.startsWith("/") && value[1] !== "/" && value[1] !== "\\";
}

export const Route = createFileRoute("/")({
	validateSearch: (search: Record<string, unknown>): LandingSearch => ({
		redirect:
			typeof search.redirect === "string" && isLocalPath(search.redirect)
				? search.redirect
				: undefined,
		error: typeof search.error === "string" ? search.error : undefined,
	}),
	// A signed-in visitor goes on to the app. When the session can't be read, the landing page still shows.
	beforeLoad: async ({ context, search }) => {
		const user = await context.queryClient
			.ensureQueryData(currentUserQuery)
			.catch(() => null);
		if (user) {
			throw redirect({ href: search.redirect ?? "/dashboard" });
		}
	},
	component: Landing,
});

function Landing() {
	const { redirect, error } = Route.useSearch();
	useDocumentTitle(m.login_title());

	const features = [
		{ icon: <CheckCircle size={15} />, text: m.login_car1() },
		{ icon: <Shield size={15} />, text: m.login_car2() },
		{ icon: <MapPin size={15} />, text: m.login_car3() },
	];

	return (
		<div className="flex min-h-screen">
			{/* Left panel — hidden on mobile */}
			<div className="hidden sm:flex flex-1 flex-col justify-center items-center p-12 bg-linear-to-br from-brand-navy via-brand-blue to-brand-violet relative overflow-hidden">
				<div className="absolute inset-0 opacity-[.07] bg-[radial-gradient(circle,white_1px,transparent_1px)] bg-size-[32px_32px]" />
				<div className="relative max-w-xs text-center">
					<div className="w-18 h-18 rounded-[22px] mx-auto mb-6 bg-white/10 backdrop-blur-[10px] flex items-center justify-center border border-white/20">
						<span className="text-white text-3xl font-black">S</span>
					</div>
					<h1 className="text-white text-3xl font-black mb-2.5 tracking-tight">
						SGC
					</h1>
					<p className="text-white/70 text-sm leading-relaxed mb-12">
						{m.login_description()}
					</p>
					{features.map((item) => (
						<div
							key={item.text}
							className="flex items-center gap-2.5 text-left mb-3"
						>
							<span className="text-white/50 shrink-0">{item.icon}</span>
							<span className="text-white/80 text-sm">{item.text}</span>
						</div>
					))}
				</div>
			</div>

			{/* Right panel */}
			<div className="flex-1 sm:flex-none sm:w-105 flex flex-col justify-center items-center p-8 sm:p-12 relative bg-surf">
				{/* Top controls */}
				<div className="absolute top-4 right-4 flex gap-1.5 items-center">
					<LanguageSwitcher />
					<ModeToggle />
				</div>

				<div className="w-full max-w-77.5">
					<h2 className="text-[22px] font-black mb-1 tracking-tight text-text-col">
						{m.login_title()}
					</h2>
					<p className="text-sm mb-6 text-muted">{m.login_subtitle()}</p>

					{/* An unknown code shows the general message, never the parameter itself. */}
					{error && (
						<p
							role="alert"
							className="mb-4 rounded-lg border border-border bg-red-light px-3 py-2.5 text-sm text-red-text"
						>
							{signInErrorMessage(error)}
						</p>
					)}

					{/* A full-page navigation: the BFF signs in with Keycloak, then comes back to the page asked for (ADR-0006). */}
					<a
						href={signInUrl(localizeHref(redirect ?? "/dashboard"))}
						className="flex min-h-11 w-full items-center justify-center rounded-[9px] text-sm font-bold text-white bg-linear-to-r from-brand-blue to-brand-violet hover:opacity-90 transition-opacity focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-text"
					>
						{m.login_submit()}
					</a>
				</div>
			</div>
		</div>
	);
}
