// The exit demo of Phase 0 (docs/phases/00-foundations.md, §1), steps 2 to 7, against the stack that the AppHost starts (step 1).
// Step 8 is CI itself.

import { type Browser, expect, type Page, test } from "@playwright/test";
import {
	call,
	escapeRegExp,
	localeOf,
	otherLanguagesLines,
	pattern,
	signIn,
	signOut,
	t,
} from "./app";

const admin = "admin@demo.test";
const reader = "reader@demo.test";

type Branding = { displayName: string; accentColor: string };

/** What step 5 saves: a name of its own on each run, and an accent with 5.5:1 against white text. */
const changed: Branding = {
	displayName: `Démo E2E ${Date.now().toString(36)}`,
	accentColor: "#0f766e",
};
let original: Branding | undefined;

/** Signs the admin in, in a context of its own, so that the demo's browser still meets Keycloak's form. */
async function asAdmin(
	browser: Browser,
	action: (page: Page) => Promise<void>,
) {
	const context = await browser.newContext();
	try {
		const page = await context.newPage();
		await signIn(page, admin);
		await action(page);
	} finally {
		await context.close();
	}
}

// A developer's stack keeps its data between runs. Start from the admin's first sign-in: French, light, the tour not seen yet.
test.beforeAll(async ({ browser }) => {
	await asAdmin(browser, async (page) => {
		const reset = await call(page, "PATCH", "/api/v1/me/preferences", {
			locale: "fr",
			theme: "light",
			tourCompleted: false,
		});
		expect(reset.status).toBe(204);
		const branding = await call(page, "GET", "/api/v1/tenant/branding");
		expect(branding.status).toBe(200);
		original = branding.body as Branding;
	});
});

// The branding goes back to what it was, even when the demo failed on the way.
test.afterAll(async ({ browser }) => {
	const before = original;
	if (before === undefined) return;
	await asAdmin(browser, async (page) => {
		const restore = await call(page, "PUT", "/api/v1/tenant/branding", before);
		expect(restore.status).toBe(200);
	});
});

test("the exit demo", async ({ page }) => {
	const before = original as Branding;

	await test.step("2. the landing page offers to sign in", async () => {
		await page.goto("/");
		await expect(
			page.getByRole("link", { name: t("fr", "login_submit") }),
		).toBeVisible();
	});

	await test.step("3. the admin signs in: the demo tenant, in French, and the tour", async () => {
		await signIn(page, admin);
		expect(localeOf(page.url())).toBe("fr");
		await expect(page.getByRole("heading", { level: 1 })).toHaveText(
			t("fr", "nav_dashboard"),
		);
		await expect(page.getByRole("main")).toContainText(before.displayName);

		const tour = page.getByRole("dialog", {
			name: t("fr", "tour_dashboard_title"),
		});
		await expect(tour).toBeVisible();
		await tour.getByRole("button", { name: t("fr", "tour_skip") }).click();
		await expect(tour).toBeHidden();
	});

	await test.step("4. every visible string follows the language, then the theme turns dark", async () => {
		for (const [from, to] of [
			["fr", "en"],
			["en", "ht"],
		] as const) {
			await page
				.getByRole("button", {
					name: t(from, "login_changeLanguage", { lang: to.toUpperCase() }),
				})
				.click();
			await page.waitForURL(new RegExp(`/${to}/dashboard$`));
			await expect(page.getByRole("heading", { level: 1 })).toHaveText(
				t(to, "nav_dashboard"),
			);
			await expect(page.getByRole("main")).toContainText(
				pattern(to, "dashboard_welcome"),
			);
			expect(await otherLanguagesLines(page, to)).toEqual([]);
		}

		await page
			.getByRole("button", { name: t("ht", "theme_switchToDark") })
			.click();
		await expect(page.locator("html")).toHaveClass(/\bdark\b/);
		// Saved: the button now offers the light theme.
		await expect(
			page.getByRole("button", { name: t("ht", "theme_switchToLight") }),
		).toBeEnabled();
	});

	await test.step("5. the branding changes, and the side bar and the accent follow at once", async () => {
		await page.getByRole("link", { name: t("ht", "nav_settings") }).click();
		await expect(page.getByRole("heading", { level: 1 })).toHaveText(
			t("ht", "nav_settings"),
		);
		await page
			.getByLabel(t("ht", "settings_displayName"))
			.fill(changed.displayName);
		await page
			.getByLabel(t("ht", "settings_accentColor"), { exact: true })
			.fill(changed.accentColor);
		await page.getByRole("button", { name: t("ht", "c_save") }).click();
		await expect(page.getByText(t("ht", "settings_saved"))).toBeVisible();

		await expect(page.getByTitle(changed.displayName)).toHaveText(
			changed.displayName,
		);
		await expect(page.locator(".tenant-accent")).toHaveAttribute(
			"style",
			new RegExp(`--tenant-accent:\\s*${changed.accentColor}`, "i"),
		);
	});

	await test.step("6. the audit log lists the sign-in and the branding change, and its chain is intact", async () => {
		await page.getByRole("link", { name: t("ht", "nav_audit") }).click();
		const rows = page.getByRole("table").getByRole("row");
		const brandingChange = rows
			.filter({ hasText: t("ht", "audit_action_tenancy_branding_changed") })
			.filter({ hasText: changed.displayName });
		// Audit entries arrive through the outbox, a moment after the change.
		await expect(async () => {
			await page.reload();
			await expect(brandingChange).toBeVisible({ timeout: 2_000 });
		}).toPass({ timeout: 30_000 });
		// Before → after.
		await expect(brandingChange).toContainText(
			new RegExp(
				`${escapeRegExp(before.displayName)}\\s*→\\s*${escapeRegExp(changed.displayName)}`,
			),
		);
		await expect(
			rows
				.filter({ hasText: t("ht", "audit_action_identity_user_signed_in") })
				.first(),
		).toBeVisible();

		await page.getByRole("button", { name: t("ht", "audit_verify") }).click();
		await expect(page.getByText(pattern("ht", "audit_intact"))).toBeVisible();
	});

	await test.step("7. the reader sees the branding read-only, and the API refuses the change", async () => {
		await signOut(page);
		await expect(
			page.getByRole("link", { name: t("fr", "login_submit") }),
		).toBeVisible();

		await signIn(page, reader);
		const locale = localeOf(page.url());
		await expect(page.getByRole("heading", { level: 1 })).toHaveText(
			t(locale, "nav_dashboard"),
		);
		// The reader's own first sign-in opens the tour too.
		const tour = page.getByRole("dialog");
		if (await tour.isVisible()) {
			await tour.getByRole("button", { name: t(locale, "tour_skip") }).click();
			await expect(tour).toBeHidden();
		}

		await page.getByRole("link", { name: t(locale, "nav_settings") }).click();
		await expect(page.getByText(t(locale, "settings_readOnly"))).toBeVisible();
		await expect(
			page.getByRole("button", { name: t(locale, "c_save") }),
		).toHaveCount(0);
		await expect(
			page.getByLabel(t(locale, "settings_displayName")),
		).toHaveAttribute("readonly", "");

		const save = await call(page, "PUT", "/api/v1/tenant/branding", changed);
		expect(save.status).toBe(403);
		expect(save.body?.code).toBe("authorization.permission_missing");
	});
});
