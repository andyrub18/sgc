import {
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
} from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { assignLocation } from "#/lib/navigate";
import { json, stubFetch } from "#/test/fetch";
import { withQueryClient } from "#/test/query-client";
import fr from "../../../messages/fr.json";
import { SignOutButton } from "./SignOutButton";

vi.mock("#/lib/navigate", () => ({ assignLocation: vi.fn() }));

function renderButton() {
	const { wrapper: Wrapper } = withQueryClient();
	render(
		<Wrapper>
			<SignOutButton />
		</Wrapper>,
	);
	return screen.getByRole<HTMLButtonElement>("button", { name: fr.nav_logout });
}

afterEach(() => {
	cleanup();
	vi.unstubAllGlobals();
	vi.mocked(assignLocation).mockClear();
});

describe("SignOutButton", () => {
	it("ends the session, then leaves for the identity provider", async () => {
		const sent = stubFetch(() =>
			json(200, {
				redirectUrl: "http://localhost:8180/logout?id_token_hint=x",
			}),
		);
		const button = renderButton();

		fireEvent.click(button);

		await waitFor(() =>
			expect(assignLocation).toHaveBeenCalledWith(
				"http://localhost:8180/logout?id_token_hint=x",
			),
		);
		expect(sent.map((s) => `${s.method} ${s.path}`)).toEqual([
			"POST /bff/logout",
		]);
		expect(sent[0].request.headers.get("X-CSRF")).toBe("1");
		// The browser is leaving: no second sign-out meanwhile.
		expect(button.disabled).toBe(true);
	});

	it("sends one request however often it's clicked", async () => {
		let answer: (response: Response) => void = () => {};
		const sent = stubFetch(
			() => new Promise<Response>((resolve) => (answer = resolve)),
		);
		const button = renderButton();

		fireEvent.click(button);
		await waitFor(() => expect(button.disabled).toBe(true));
		fireEvent.click(button);
		answer(json(200, { redirectUrl: "/" }));

		await waitFor(() => expect(assignLocation).toHaveBeenCalledTimes(1));
		expect(sent).toHaveLength(1);
	});

	it("stays signed in when signing out fails, and says why", async () => {
		vi.stubGlobal(
			"fetch",
			vi.fn(() => Promise.reject(new TypeError("Failed to fetch"))),
		);
		const button = renderButton();

		fireEvent.click(button);

		expect((await screen.findByRole("alert")).textContent).toContain(
			fr.err_network_unreachable,
		);
		expect(assignLocation).not.toHaveBeenCalled();
		expect(button.disabled).toBe(false);
	});
});
