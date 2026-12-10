// Temporary (G1): stands in for the session until G4 (useCurrentUser() on /bff/user)
// and G5 (PATCH /api/v1/me/preferences) replace it. Delete this file then.

export type StubUser = {
	displayName: string;
	tourCompleted: boolean;
};

export const stubUser: StubUser = { displayName: "", tourCompleted: false };

/** G5 sends { "tourCompleted": true } to PATCH /api/v1/me/preferences. */
export async function markTourCompleted(): Promise<void> {}
