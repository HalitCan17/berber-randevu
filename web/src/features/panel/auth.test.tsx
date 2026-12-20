import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { createMemoryRouter, RouterProvider } from "react-router";
import { beforeEach, describe, expect, it } from "vitest";
import { fakeApi, type FakeApi } from "../../test/fakeApi";
import { InvitePage } from "./InvitePage";
import { LoginPage, safeNext } from "./LoginPage";
import { PanelLayout } from "./PanelLayout";

const shop = {
  name: "Moda Berber", address: null, phone: null,
  timeZoneId: "Europe/Istanbul", cancellationCutoffHours: 2, bookingHorizonDays: 30,
};
const owner = { email: "owner@test.local", role: "Owner", barberId: null };

function renderAt(path: string) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const router = createMemoryRouter(
    [
      { path: "/panel/giris", element: <LoginPage /> },
      { path: "/davet/:token", element: <InvitePage /> },
      { path: "/panel", element: <PanelLayout />, children: [{ path: "*", element: <p>Panel içeriği</p> }, { index: true, element: <p>Panel içeriği</p> }] },
    ],
    { initialEntries: [path] },
  );
  render(
    <QueryClientProvider client={client}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
  return router;
}

let server: FakeApi;

beforeEach(() => {
  server = fakeApi()
    .on("GET", "/api/auth/csrf", () => ({ body: { token: "csrf-1" } }))
    .on("GET", "/api/public/shop", () => ({ body: shop }))
    .on("GET", "/api/auth/me", () => ({ status: 401 }));
});

describe("panel sign-in", () => {
  it("sends visitors without a session to the sign-in page, remembering where they were going", async () => {
    const router = renderAt("/panel/ayarlar");

    expect(await screen.findByRole("heading", { name: "Panel girişi" })).toBeInTheDocument();
    expect(router.state.location.search).toBe("?next=%2Fpanel%2Fayarlar");
  });

  it("signs in and goes back to the page that was asked for", async () => {
    const user = userEvent.setup();
    server.on("POST", "/api/auth/login", () => ({ body: owner }));
    const router = renderAt("/panel/giris?next=%2Fpanel%2Fayarlar");

    await user.type(await screen.findByLabelText("E-posta"), "owner@test.local");
    await user.type(screen.getByLabelText("Şifre"), "Owner-Test-123");
    await user.click(screen.getByRole("button", { name: "Giriş yap" }));

    expect(await screen.findByText("Panel içeriği")).toBeInTheDocument();
    expect(router.state.location.pathname).toBe("/panel/ayarlar");
    const login = server.calls.find((c) => c.path === "/api/auth/login");
    expect(login?.body).toEqual({ email: "owner@test.local", password: "Owner-Test-123" });
    expect(screen.getByText("owner@test.local")).toBeInTheDocument();
  });

  it("shows the server's message when the password is wrong", async () => {
    const user = userEvent.setup();
    server.on("POST", "/api/auth/login", () => ({
      status: 401, body: { title: "E-posta veya şifre hatalı.", code: "invalid_credentials" },
    }));
    renderAt("/panel/giris");

    await user.type(await screen.findByLabelText("E-posta"), "owner@test.local");
    await user.type(screen.getByLabelText("Şifre"), "yanlis");
    await user.click(screen.getByRole("button", { name: "Giriş yap" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("E-posta veya şifre hatalı.");
  });

  it("never redirects outside the panel after signing in", () => {
    expect(safeNext("https://kotu.example/")).toBe("/panel");
    expect(safeNext("//kotu.example")).toBe("/panel");
    expect(safeNext("/panel/ayarlar")).toBe("/panel/ayarlar");
    expect(safeNext(null)).toBe("/panel");
  });

  it("signs out", async () => {
    const user = userEvent.setup();
    server.on("GET", "/api/auth/me", () => ({ body: owner })).on("POST", "/api/auth/logout", () => ({ status: 204 }));
    const router = renderAt("/panel");

    await user.click(await screen.findByRole("button", { name: "Çıkış yap" }));

    expect(await screen.findByRole("heading", { name: "Panel girişi" })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe("/panel/giris");
  });
});

describe("barber invite", () => {
  it("creates the account and opens the panel", async () => {
    const user = userEvent.setup();
    server
      .on("GET", "/api/auth/invites/inv-1", () => ({ body: { email: "ali@test.local", expiresUtc: "2030-01-14T00:00:00Z" } }))
      .on("POST", "/api/auth/accept-invite", () => ({ body: { email: "ali@test.local", role: "Barber", barberId: "brb-ali" } }));
    const router = renderAt("/davet/inv-1");

    expect(await screen.findByText("ali@test.local")).toBeInTheDocument();
    await user.type(screen.getByLabelText("Görünen adın"), "Ali Usta");
    await user.type(screen.getByLabelText("Şifre"), "berber123");
    await user.click(screen.getByRole("button", { name: "Hesabımı oluştur" }));

    expect(await screen.findByText("Panel içeriği")).toBeInTheDocument();
    expect(router.state.location.pathname).toBe("/panel");
    expect(server.calls.find((c) => c.path === "/api/auth/accept-invite")?.body).toEqual({
      token: "inv-1", displayName: "Ali Usta", password: "berber123",
    });
  });

  it("shows a weak password message next to the password field", async () => {
    const user = userEvent.setup();
    server
      .on("GET", "/api/auth/invites/inv-1", () => ({ body: { email: "ali@test.local", expiresUtc: "2030-01-14T00:00:00Z" } }))
      .on("POST", "/api/auth/accept-invite", () => ({
        status: 400, body: { title: "One or more validation errors occurred.", errors: { password: ["Şifre en az 8 karakter olmalı."] } },
      }));
    renderAt("/davet/inv-1");

    await screen.findByText("ali@test.local");
    await user.type(screen.getByLabelText("Görünen adın"), "Ali Usta");
    await user.type(screen.getByLabelText("Şifre"), "kisa");
    await user.click(screen.getByRole("button", { name: "Hesabımı oluştur" }));

    expect(await screen.findByLabelText("Şifre")).toHaveAccessibleDescription("Şifre en az 8 karakter olmalı.");
  });

  it("explains an expired or used invite", async () => {
    server.on("GET", "/api/auth/invites/eski", () => ({ status: 404 }));
    renderAt("/davet/eski");

    expect(await screen.findByRole("heading", { name: "Davet geçersiz" })).toBeInTheDocument();
  });
});
