import { createServerFn } from "@tanstack/react-start";
import { getCookie, setCookie } from "@tanstack/react-start/server";
import { z } from "zod";

const themeSchema = z.enum(["light", "dark"]).catch("light");
const cookieKey = "_preferred-theme";

export type Theme = z.infer<typeof themeSchema>;

export const getThemeServerFn = createServerFn().handler(async () => {
	return themeSchema.parse(getCookie(cookieKey));
});

export const setThemeServerFn = createServerFn({ method: "POST" })
	.inputValidator(themeSchema)
	.handler(async ({ data }) => {
		setCookie(cookieKey, data, {
			maxAge: 60 * 60 * 24 * 365, // 1 year
			path: "/",
		});
	});
