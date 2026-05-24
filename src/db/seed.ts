/**
 * Dev seed — creates the first super-admin user.
 * Run with: npm run db:seed
 *
 * Credentials (dev only):
 *   Email:    admin@sgc.dev
 *   Password: Admin1234!
 */
import { eq } from "drizzle-orm";

import { db } from "#/db";
import { user } from "#/db/schema";
import { auth } from "#/integrations/better-auth/auth";

const ADMIN_EMAIL = "admin@sgc.dev";
const ADMIN_PASSWORD = "Admin1234!";
const ADMIN_NAME = "Super Admin";

async function seed() {
	const [existing] = await db
		.select({ id: user.id })
		.from(user)
		.where(eq(user.email, ADMIN_EMAIL))
		.limit(1);

	if (existing) {
		console.log("Dev admin already exists — skipping.");
		return;
	}

	// better-auth handles password hashing; we set role to admin afterwards
	await auth.api.signUpEmail({
		body: {
			email: ADMIN_EMAIL,
			password: ADMIN_PASSWORD,
			name: ADMIN_NAME,
		},
		headers: new Headers(),
	});

	await db
		.update(user)
		.set({ role: "admin" })
		.where(eq(user.email, ADMIN_EMAIL));

	console.log("✓ Dev admin created");
	console.log(`  Email:    ${ADMIN_EMAIL}`);
	console.log(`  Password: ${ADMIN_PASSWORD}`);
}

seed()
	.catch((err) => {
		console.error("Seed failed:", err);
		process.exit(1);
	})
	.finally(() => process.exit(0));
