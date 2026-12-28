import {
	type QueryKey,
	useMutation,
	useQueryClient,
} from "@tanstack/react-query";

/**
 * A change to what the page shows. It's over once the page has `stale` again, so that a dialog closes on things as they are now.
 * A refusal loads it again too, without waiting: someone else may have changed it first.
 */
export function useChange<TVariables, TData>(
	change: (variables: TVariables) => Promise<TData>,
	stale: readonly QueryKey[],
) {
	const queryClient = useQueryClient();
	const reload = () =>
		Promise.all(
			stale.map((queryKey) => queryClient.invalidateQueries({ queryKey })),
		);
	return useMutation({
		mutationFn: change,
		onSuccess: reload,
		onError: () => void reload(),
	});
}
