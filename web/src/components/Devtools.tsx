import { ReactQueryDevtools } from "@tanstack/react-query-devtools";
import { TanStackRouterDevtools } from "@tanstack/react-router-devtools";

// Development only: routes/__root.tsx loads it when import.meta.env.DEV is true.
export default function Devtools() {
	return (
		<>
			<TanStackRouterDevtools position="bottom-left" />
			<ReactQueryDevtools buttonPosition="bottom-right" />
		</>
	);
}
