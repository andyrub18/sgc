import { createFileRoute, redirect } from "@tanstack/react-router";
import { getSession } from "#/lib/auth/authHandler";

export const Route = createFileRoute("/_main/dashboard")({
	beforeLoad: async () => {
		const session = await getSession();
		if (!session) throw redirect({ to: "/" });
	},
	component: Dashboard,
});

function Dashboard() {
	return (
		<div className="p-8">
			<h1 className="text-4xl font-bold">Welcome to TanStack Start</h1>
			<p className="mt-4 text-lg">
				Edit <code>src/routes/_main/dashboard.tsx</code> to get started.
			</p>
		</div>
	);
}
