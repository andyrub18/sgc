import { createFileRoute, Outlet } from "@tanstack/react-router";

export const Route = createFileRoute("/_main/sops")({
	component: Sops,
});

function Sops() {
	return (
		<div className="p-8">
			<Outlet />
		</div>
	);
}
