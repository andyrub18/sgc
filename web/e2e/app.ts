// What the exit demo's test needs from the app: its messages, signing in and out, and calls to its API.

import { readFileSync } from "node:fs";
import { expect, type Page } from "@playwright/test";

export const locales = ["fr", "en", "ht"] as const;
export type Locale = (typeof locales)[number];

/** The development realm's accounts share this password (README). For local development only. */
const password = "sgc-dev-2026";

const messages = Object.fromEntries(
	locales.map((locale) => [
		locale,
		JSON.parse(
			readFileSync(
				new URL(`../messages/${locale}.json`, import.meta.url),
				"utf8",
			),
		) as Record<string, string>,
	]),
) as Record<Locale, Record<string, string>>;

/** A message as the UI shows it, with its placeholders filled in. */
export function t(
	locale: Locale,
	key: string,
	params: Record<string, string> = {},
): string {
	const message = messages[locale][key];
	if (message === undefined) throw new Error(`No message ${key} in ${locale}.`);
	return message.replace(
		/\{(\w+)\}/g,
		(_, name: string) => params[name] ?? `{${name}}`,
	);
}

export function escapeRegExp(text: string): string {
	return text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

/** A message whatever its placeholders hold. */
export function pattern(locale: Locale, key: string): RegExp {
	return new RegExp(escapeRegExp(t(locale, key)).replace(/\\\{\w+\\\}/g, ".+"));
}

/** The page's language, from its address: English and Creole have a prefix, French none (vite.config.ts). */
export function localeOf(url: string): Locale {
	const prefix = new URL(url).pathname.split("/")[1];
	return prefix === "en" || prefix === "ht" ? prefix : "fr";
}

/**
 * The lines of the page that are another language's message, where that message differs from this language's.
 * Empty when every visible string follows the language. A message of placeholders alone, such as a date's ("{day} {month} {year}"),
 * is left out: it has no word of its language, and would match any line.
 */
export async function otherLanguagesLines(
	page: Page,
	locale: Locale,
): Promise<string[]> {
	const lines = (await page.locator("body").innerText())
		.split("\n")
		.map((line) => line.trim())
		.filter(Boolean);
	const others = locales
		.filter((other) => other !== locale)
		.flatMap((other) =>
			Object.keys(messages[other])
				.filter(
					(key) =>
						!key.startsWith("$") &&
						/\p{L}/u.test(messages[other][key].replace(/\{\w+\}/g, "")) &&
						messages[other][key] !== messages[locale][key],
				)
				.map((key) => new RegExp(`^${pattern(other, key).source}$`)),
		);
	return lines.filter((line) => others.some((other) => other.test(line)));
}

/** Signs in through Keycloak from the landing page, which is in French, and waits for the dashboard. */
export async function signIn(page: Page, email: string): Promise<void> {
	await page.goto("/");
	await page.getByRole("link", { name: t("fr", "login_submit") }).click();
	await expect(page).toHaveURL(/\/realms\/sgc-dev\//);
	await page.locator("#username").fill(email);
	await page.locator("#password").fill(password);
	await page.locator("#kc-login").click();
	await page.waitForURL(/\/dashboard$/);
	// The shell's guard first loads the page again in the user's saved language, if it's another: the shell shows only then.
	await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
}

/** Signs out from the side bar: the BFF, then Keycloak, bring the browser back to the landing page. */
export async function signOut(page: Page): Promise<void> {
	await page
		.getByRole("button", { name: t(localeOf(page.url()), "nav_logout") })
		.click();
	await page.waitForURL((url) => url.pathname === "/" && url.port === "3000");
}

/**
 * Calls the API with the browser's session cookie and the CSRF header (ADR-0006). Playwright sends it, not the page,
 * so a navigation of the page can't interrupt it.
 */
export async function call(
	page: Page,
	method: string,
	path: string,
	body?: unknown,
): Promise<{ status: number; body: Record<string, unknown> | undefined }> {
	const response = await page.request.fetch(path, {
		method,
		headers: { "X-CSRF": "1" },
		data: body,
	});
	const text = await response.text();
	return {
		status: response.status(),
		body: text ? (JSON.parse(text) as Record<string, unknown>) : undefined,
	};
}
