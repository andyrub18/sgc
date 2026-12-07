import { createFileRoute, redirect, useNavigate } from "@tanstack/react-router";
import { CheckCircle, MapPin, Shield } from "lucide-react";
import { useState } from "react";
import { LanguageSwitcher } from "#/components/language-switcher";
import { ModeToggle } from "#/components/mode-toggle";
import { authClient } from "#/integrations/better-auth/auth-client";
import { getSession } from "#/lib/auth/authHandler";
import { m } from "#/paraglide/messages";

export const Route = createFileRoute("/")({
	beforeLoad: async () => {
		const session = await getSession();
		if (session) throw redirect({ to: "/dashboard" });
	},
	component: Login,
});

function Login() {
	const navigate = useNavigate();
	const [email, setEmail] = useState("");
	const [password, setPassword] = useState("");
	const [error, setError] = useState("");
	const [isLoading, setIsLoading] = useState(false);

	async function handleSubmit(e: React.SyntheticEvent) {
		e.preventDefault();
		setError("");
		setIsLoading(true);

		const result = await authClient.signIn.email({ email, password });

		setIsLoading(false);

		if (result.error) {
			setError(result.error.message ?? "Authentication failed");
			return;
		}

		navigate({ to: "/dashboard" });
	}

	const features = [
		{ icon: <CheckCircle size={15} />, text: m.login_car1() },
		{ icon: <Shield size={15} />, text: m.login_car2() },
		{ icon: <MapPin size={15} />, text: m.login_car3() },
	];

	return (
		<div className="flex min-h-screen">
			{/* Left panel — hidden on mobile */}
			<div className="hidden sm:flex flex-1 flex-col justify-center items-center p-12 bg-linear-to-br from-[#0F2472] via-[#1D4ED8] to-[#6D28D9] relative overflow-hidden">
				<div
					className="absolute inset-0 opacity-[.07]"
					style={{
						backgroundImage: "radial-gradient(circle,#fff 1px,transparent 1px)",
						backgroundSize: "32px 32px",
					}}
				/>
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
			<div className="flex-1 sm:flex-none sm:w-105 flex flex-col justify-center items-center p-8 sm:p-12 relative bg-white dark:bg-[#0C1525]">
				{/* Top controls */}
				<div className="absolute top-4 right-4 flex gap-1.5 items-center">
					<LanguageSwitcher />
					<ModeToggle />
				</div>

				<div className="w-full max-w-77.5">
					<h2 className="text-[22px] font-black mb-1 tracking-tight text-[#0F172A] dark:text-[#E0EAFF]">
						{m.login_title()}
					</h2>
					<p className="text-sm mb-6 text-[#5A6B8A] dark:text-[#6B85AA]">
						{m.login_subtitle()}
					</p>

					<form onSubmit={handleSubmit} className="flex flex-col gap-3.5">
						<div>
							<label
								htmlFor="login-email"
								className="uppercase text-xs font-extrabold block mb-1.5 tracking-wider text-[#5A6B8A] dark:text-[#6B85AA]"
							>
								{m.login_email()}
							</label>
							<input
								id="login-email"
								type="email"
								value={email}
								onChange={(e) => setEmail(e.target.value)}
								placeholder="mc.dupont@konbitek.ht"
								required
								className="w-full p-2.5 rounded-[9px] text-sm outline-none border border-[#DDE3F0] dark:border-[#172033] bg-[#F4F7FD] dark:bg-[#111E33] text-[#0F172A] dark:text-[#E0EAFF] placeholder:text-[#5A6B8A]/50 dark:placeholder:text-[#6B85AA]/50"
							/>
						</div>

						<div>
							<div className="flex justify-between mb-1.5">
								<label
									htmlFor="login-pass"
									className="uppercase text-xs font-extrabold tracking-wider text-[#5A6B8A] dark:text-[#6B85AA]"
								>
									{m.login_password()}
								</label>
								<button
									type="button"
									className="text-xs text-blue-600 dark:text-blue-400 hover:underline cursor-pointer"
								>
									{m.login_forgot()}
								</button>
							</div>
							<input
								id="login-pass"
								type="password"
								value={password}
								onChange={(e) => setPassword(e.target.value)}
								required
								className="w-full p-2.5 rounded-[9px] text-sm outline-none border border-[#DDE3F0] dark:border-[#172033] bg-[#F4F7FD] dark:bg-[#111E33] text-[#0F172A] dark:text-[#E0EAFF]"
							/>
						</div>

						{error && (
							<p className="text-xs text-red-500 dark:text-red-400">{error}</p>
						)}

						<button
							type="submit"
							disabled={isLoading}
							className="mt-1 w-full py-2.5 rounded-[9px] text-sm font-bold text-white bg-linear-to-r from-[#1D4ED8] to-[#6D28D9] hover:opacity-90 transition-opacity disabled:opacity-60 cursor-pointer disabled:cursor-not-allowed"
						>
							{isLoading ? "…" : m.login_submit()}
						</button>
					</form>
				</div>
			</div>
		</div>
	);
}
