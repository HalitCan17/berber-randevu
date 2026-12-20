import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { createMemoryRouter, RouterProvider } from "react-router";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { fakeApi, type FakeApi } from "../../test/fakeApi";
import { CalendarPage } from "./CalendarPage";
import { PanelLayout } from "./PanelLayout";

// Monday 7 January 2030, 12:00 in Istanbul.
const NOW = new Date("2030-01-07T09:00:00Z");

const shop = {
  name: "Moda Berber", address: null, phone: null,
  timeZoneId: "Europe/Istanbul", cancellationCutoffHours: 2, bookingHorizonDays: 30,
};
const owner = { email: "owner@test.local", role: "Owner", barberId: null };
const barbers = [
  { id: "brb-ali", displayName: "Ali Usta", isActive: true },
  { id: "brb-can", displayName: "Can", isActive: true },
];
const services = [
  { id: "svc-cut", name: "Saç kesimi", durationMinutes: 30, priceTry: 350, isActive: true },
  { id: "svc-beard", name: "Sakal tıraşı", durationMinutes: 20, priceTry: 200, isActive: true },
];
const appt = (over: Record<string, unknown>) => ({
  barberId: "brb-ali", barberName: "Ali Usta", serviceId: "svc-cut", serviceName: "Saç kesimi",
  status: "Booked", customerPhone: "+905321112233", customerEmail: null, wasAnyBarber: false, ...over,
});
const day = [
  appt({ id: "a-past", startUtc: "2030-01-07T07:00:00+00:00", endUtc: "2030-01-07T07:30:00+00:00", customerName: "Ayşe Yılmaz" }),
  appt({ id: "a-done", startUtc: "2030-01-07T06:00:00+00:00", endUtc: "2030-01-07T06:30:00+00:00", customerName: "Mehmet Kaya", status: "Completed" }),
  appt({ id: "a-gone", startUtc: "2030-01-07T08:00:00+00:00", endUtc: "2030-01-07T08:30:00+00:00", customerName: "Zeynep Ak", status: "CancelledByCustomer" }),
  appt({
    id: "a-later", barberId: "brb-can", barberName: "Can", startUtc: "2030-01-07T11:00:00+00:00", endUtc: "2030-01-07T11:30:00+00:00",
    customerName: "Burak Demir", wasAnyBarber: true,
  }),
];

function renderCalendar() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const router = createMemoryRouter(
    [{ path: "/panel", element: <PanelLayout />, children: [{ index: true, element: <CalendarPage /> }] }],
    { initialEntries: ["/panel"] },
  );
  render(
    <QueryClientProvider client={client}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
}

let server: FakeApi;

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(NOW);
  server = fakeApi()
    .on("GET", "/api/auth/csrf", () => ({ body: { token: "csrf-1" } }))
    .on("GET", "/api/public/shop", () => ({ body: shop }))
    .on("GET", "/api/auth/me", () => ({ body: owner }))
    .on("GET", "/api/panel/barbers", () => ({ body: barbers }))
    .on("GET", "/api/panel/services", () => ({ body: services }))
    .on("GET", "/api/panel/appointments", (_, url) => ({
      body: url.searchParams.get("from") === "2030-01-06T21:00:00.000Z" ? day : [],
    }));
});

const booking = (name: RegExp) => screen.findByRole("button", { name });

describe("CalendarPage", () => {
  it("shows today's bookings in a column per chair, cancelled ones only on request", async () => {
    const user = userEvent.setup();
    renderCalendar();

    expect(await screen.findByRole("heading", { level: 1, name: "7 Ocak Pazartesi" })).toBeInTheDocument();
    const ali = await screen.findByRole("group", { name: "Ali Usta" });
    const can = screen.getByRole("group", { name: "Can" });
    expect(await within(ali).findByRole("button", { name: /10:00 Ayşe Yılmaz/ })).toBeInTheDocument();
    expect(within(ali).getByRole("button", { name: /09:00 Mehmet Kaya.*Geldi/ })).toBeInTheDocument();
    expect(within(can).getByRole("button", { name: /14:00 Burak Demir/ })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Zeynep Ak/ })).not.toBeInTheDocument();
    expect(screen.getByText("3 randevu")).toBeInTheDocument();

    await user.click(screen.getByRole("checkbox", { name: /İptal edilenleri göster \(1\)/ }));
    expect(within(ali).getByRole("button", { name: /11:00 Zeynep Ak.*Müşteri iptal etti/ })).toBeInTheDocument();
  });

  it("asks for the shop's day and moves between days", async () => {
    const user = userEvent.setup();
    renderCalendar();
    await booking(/Ayşe Yılmaz/);

    expect(server.calls.map((x) => x.path)).toContain(
      "/api/panel/appointments?from=2030-01-06T21%3A00%3A00.000Z&to=2030-01-07T21%3A00%3A00.000Z",
    );

    await user.click(screen.getByRole("button", { name: "Sonraki gün" }));
    expect(await screen.findByRole("heading", { level: 1, name: "8 Ocak Salı" })).toBeInTheDocument();
    expect(await screen.findByText("Randevu yok")).toBeInTheDocument();
    expect(server.calls.map((x) => x.path)).toContain(
      "/api/panel/appointments?from=2030-01-07T21%3A00%3A00.000Z&to=2030-01-08T21%3A00%3A00.000Z",
    );

    await user.click(screen.getByRole("button", { name: "Bugün" }));
    expect(await screen.findByRole("heading", { level: 1, name: "7 Ocak Pazartesi" })).toBeInTheDocument();
  });

  it("marks a customer who came", async () => {
    const user = userEvent.setup();
    server.on("PATCH", "/api/panel/appointments/a-past/status", () => ({ body: { ...day[0], status: "Completed" } }));
    renderCalendar();

    await user.click(await booking(/Ayşe Yılmaz/));
    const sheet = screen.getByRole("dialog", { name: "Ayşe Yılmaz" });
    expect(within(sheet).getByRole("link", { name: "+905321112233" })).toHaveAttribute("href", "tel:+905321112233");

    await user.click(within(sheet).getByRole("button", { name: "Geldi" }));

    expect(server.calls.find((x) => x.method === "PATCH")?.body).toEqual({ status: "Completed" });
    expect(await screen.findByRole("status")).toHaveTextContent("Ayşe Yılmaz geldi olarak işaretlendi.");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("offers only cancelling before the time comes, and asks first", async () => {
    const user = userEvent.setup();
    server.on("PATCH", "/api/panel/appointments/a-later/status", () => ({ body: { ...day[3], status: "CancelledByShop" } }));
    renderCalendar();

    await user.click(await booking(/Burak Demir/));
    const sheet = screen.getByRole("dialog", { name: "Burak Demir" });
    expect(within(sheet).getByText(/Fark etmez/)).toBeInTheDocument();
    expect(within(sheet).queryByRole("button", { name: "Geldi" })).not.toBeInTheDocument();

    await user.click(within(sheet).getByRole("button", { name: "Randevuyu iptal et" }));
    expect(within(sheet).getByText(/müşteriye iptal mesajı gönderilecek/)).toBeInTheDocument();
    expect(server.calls.some((x) => x.method === "PATCH")).toBe(false);
    await user.click(within(sheet).getByRole("button", { name: "Evet, iptal et" }));

    expect(server.calls.find((x) => x.method === "PATCH")?.body).toEqual({ status: "CancelledByShop" });
    expect(await screen.findByRole("status")).toHaveTextContent("Burak Demir randevusu iptal edildi.");
  });

  it("shows why a status change was refused", async () => {
    const user = userEvent.setup();
    server.on("PATCH", "/api/panel/appointments/a-done/status", () => ({
      status: 409, body: { title: "Bu randevunun durumu artık değiştirilemez.", code: "invalid_transition" },
    }));
    renderCalendar();

    await user.click(await booking(/Mehmet Kaya/));
    await user.click(screen.getByRole("button", { name: "Gelmedi olarak düzelt" }));

    expect(await within(screen.getByRole("dialog")).findByRole("alert")).toHaveTextContent("artık değiştirilemez");
  });

  it("closes the details with Escape", async () => {
    const user = userEvent.setup();
    renderCalendar();

    await user.click(await booking(/Ayşe Yılmaz/));
    await user.keyboard("{Escape}");

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("adds a booking taken over the phone", async () => {
    const user = userEvent.setup();
    server.on("POST", "/api/panel/appointments", (body) => ({
      status: 201,
      body: appt({ id: "a-new", ...(body as object), endUtc: "2030-01-07T12:00:00+00:00", customerName: "Selin Koç", barberName: "Can" }),
    }));
    renderCalendar();

    await user.click(await screen.findByRole("button", { name: "Randevu ekle" }));
    const sheet = screen.getByRole("dialog", { name: "Randevu ekle" });
    await user.selectOptions(within(sheet).getByLabelText("Berber"), "brb-can");
    await user.selectOptions(within(sheet).getByLabelText("Hizmet"), "svc-cut");
    await user.type(within(sheet).getByLabelText("Saat"), "14:30");
    await user.type(within(sheet).getByLabelText("Müşterinin adı"), "Selin Koç");
    await user.type(within(sheet).getByLabelText("Telefon"), "0532 444 55 66");
    await user.click(within(sheet).getByRole("button", { name: "Randevuyu ekle" }));

    expect(server.calls.find((x) => x.method === "POST" && x.path === "/api/panel/appointments")?.body).toEqual({
      barberId: "brb-can", serviceId: "svc-cut", startUtc: "2030-01-07T11:30:00.000Z",
      name: "Selin Koç", phone: "0532 444 55 66", email: null,
    });
    expect(await screen.findByRole("status")).toHaveTextContent("Selin Koç için 7 Ocak Pazartesi 14:30 randevusu eklendi.");
  });

  it("keeps the form open when the chair is already taken", async () => {
    const user = userEvent.setup();
    server.on("POST", "/api/panel/appointments", () => ({
      status: 409, body: { title: "Bu saatte berberin başka bir randevusu var.", code: "slot_taken" },
    }));
    renderCalendar();

    await user.click(await screen.findByRole("button", { name: "Randevu ekle" }));
    const sheet = screen.getByRole("dialog", { name: "Randevu ekle" });
    await user.selectOptions(within(sheet).getByLabelText("Berber"), "brb-ali");
    await user.selectOptions(within(sheet).getByLabelText("Hizmet"), "svc-cut");
    await user.type(within(sheet).getByLabelText("Saat"), "10:00");
    await user.type(within(sheet).getByLabelText("Müşterinin adı"), "Selin Koç");
    await user.type(within(sheet).getByLabelText("Telefon"), "0532 444 55 66");
    await user.click(within(sheet).getByRole("button", { name: "Randevuyu ekle" }));

    expect(await within(sheet).findByRole("alert")).toHaveTextContent("başka bir randevusu var");
    expect(within(sheet).getByLabelText("Müşterinin adı")).toHaveValue("Selin Koç");
  });

  it("checks the form before sending", async () => {
    const user = userEvent.setup();
    renderCalendar();

    await user.click(await screen.findByRole("button", { name: "Randevu ekle" }));
    const sheet = screen.getByRole("dialog", { name: "Randevu ekle" });
    await user.click(within(sheet).getByRole("button", { name: "Randevuyu ekle" }));

    expect(within(sheet).getByLabelText("Müşterinin adı")).toHaveAccessibleDescription("Müşterinin adını yaz.");
    expect(within(sheet).getByLabelText("Berber")).toHaveAccessibleDescription("Berberi seç.");
    expect(server.calls.some((x) => x.method === "POST")).toBe(false);
  });
});
