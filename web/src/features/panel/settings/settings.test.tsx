import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { createMemoryRouter, RouterProvider } from "react-router";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { fakeApi, type FakeApi } from "../../../test/fakeApi";
import { OwnerOnly, PanelLayout } from "../PanelLayout";
import { BarberPage } from "./BarberPage";
import { BarbersPage } from "./BarbersPage";
import { MessagesPage } from "./MessagesPage";
import { ServicesPage } from "./ServicesPage";
import { ShopPage } from "./ShopPage";
import { rangeDates, StatsPage } from "./StatsPage";

// Monday 7 January 2030, 12:00 in Istanbul.
const NOW = new Date("2030-01-07T09:00:00Z");

const shop = {
  name: "Moda Berber", address: "Moda Cad. 12", phone: "0216 555 44 33",
  timeZoneId: "Europe/Istanbul", cancellationCutoffHours: 2, bookingHorizonDays: 30,
};
const shopSettings = { ...shop, minLeadMinutes: 60, retentionMonths: 12 };
const owner = { email: "owner@test.local", role: "Owner", barberId: null };
const barberMe = { email: "ali@test.local", role: "Barber", barberId: "brb-ali" };
const services = [{ id: "svc-cut", name: "Saç kesimi", durationMinutes: 30, priceTry: 350, isActive: true }];
const ali = {
  id: "brb-ali", displayName: "Ali Usta", isActive: true, hasAccount: true, serviceIds: ["svc-cut"],
  workingHours: [{ dayOfWeek: "Monday", start: "09:00:00", end: "19:00:00" }],
  breaks: [{ dayOfWeek: "Monday", start: "13:00:00", end: "14:00:00" }],
  timeOffs: [],
};
const stranded = {
  id: "apt-9", barberId: "brb-ali", barberName: "Ali Usta", serviceId: "svc-cut", serviceName: "Saç kesimi",
  startUtc: "2030-01-14T15:00:00+00:00", endUtc: "2030-01-14T15:30:00+00:00", status: "Booked",
  customerName: "Ayşe Yılmaz", customerPhone: "+905321112233", customerEmail: null, wasAnyBarber: false,
};
const conflict = {
  status: 409,
  body: { title: "Bu değişiklik mevcut randevularla çakışıyor.", code: "conflicts", conflicts: [stranded] },
};

function renderPanel(path: string) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const router = createMemoryRouter(
    [
      {
        path: "/panel",
        element: <PanelLayout />,
        children: [
          { index: true, element: <p>Takvim</p> },
          { path: "berberler", element: <OwnerOnly><BarbersPage /></OwnerOnly> },
          { path: "berberler/:id", element: <BarberPage /> },
          { path: "hizmetler", element: <OwnerOnly><ServicesPage /></OwnerOnly> },
          { path: "dukkan", element: <OwnerOnly><ShopPage /></OwnerOnly> },
          { path: "istatistik", element: <StatsPage /> },
          { path: "mesajlar", element: <OwnerOnly><MessagesPage /></OwnerOnly> },
        ],
      },
    ],
    { initialEntries: [path] },
  );
  render(
    <QueryClientProvider client={client}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
}

let server: FakeApi;
const lastCall = (method: string, path: string | RegExp) =>
  [...server.calls].reverse().find((c) => c.method === method && (typeof path === "string" ? c.path === path : path.test(c.path)));

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(NOW);
  server = fakeApi()
    .on("GET", "/api/auth/csrf", () => ({ body: { token: "csrf-1" } }))
    .on("GET", "/api/public/shop", () => ({ body: shop }))
    .on("GET", "/api/auth/me", () => ({ body: owner }))
    .on("GET", "/api/panel/barbers", () => ({ body: [{ id: "brb-ali", displayName: "Ali Usta", isActive: true }] }))
    .on("GET", "/api/panel/barbers/brb-ali", () => ({ body: ali }))
    .on("GET", "/api/panel/services", () => ({ body: services }))
    .on("GET", "/api/panel/settings/shop", () => ({ body: shopSettings }))
    .on("GET", "/api/panel/holidays", () => ({ body: [] }));
});

describe("weekly hours", () => {
  it("lists the bookings a change would strand and applies it only after confirming", async () => {
    const user = userEvent.setup();
    server.on("PUT", "/api/panel/barbers/brb-ali/schedule", (_, url) =>
      url.search.includes("cancelConflicts=true") ? { body: { id: null, cancelledAppointmentIds: ["apt-9"] } } : conflict);
    renderPanel("/panel/berberler/brb-ali");

    const monday = await screen.findByRole("group", { name: "Pazartesi" });
    const end = within(monday).getByLabelText("Pazartesi çalışma 1 bitiş");
    await user.clear(end);
    await user.type(end, "17:00");
    await user.click(screen.getByRole("button", { name: "Saatleri kaydet" }));

    expect(lastCall("PUT", /schedule$/)?.body).toEqual({
      workingHours: [{ dayOfWeek: "Monday", start: "09:00:00", end: "17:00:00" }],
      breaks: [{ dayOfWeek: "Monday", start: "13:00:00", end: "14:00:00" }],
    });
    const dialog = await screen.findByRole("dialog", { name: /çakışıyor/ });
    expect(within(dialog).getByText(/14 Ocak Pazartesi 18:00/)).toBeInTheDocument();
    expect(within(dialog).getByText(/Ayşe Yılmaz/)).toBeInTheDocument();

    await user.click(within(dialog).getByRole("button", { name: "1 randevuyu iptal et ve uygula" }));

    expect(lastCall("PUT", /schedule\?cancelConflicts=true$/)).toBeDefined();
    expect(await screen.findByText(/Çalışma saatleri kaydedildi\. 1 randevu iptal edildi/)).toBeInTheDocument();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("opens a closed day and catches an end before its start", async () => {
    const user = userEvent.setup();
    renderPanel("/panel/berberler/brb-ali");

    const tuesday = await screen.findByRole("group", { name: "Salı" });
    expect(within(tuesday).getByText("Kapalı")).toBeInTheDocument();
    await user.click(within(tuesday).getByRole("button", { name: "Salı aç" }));
    const end = within(tuesday).getByLabelText("Salı çalışma 1 bitiş");
    await user.clear(end);
    await user.type(end, "08:00");
    await user.click(screen.getByRole("button", { name: "Saatleri kaydet" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("Salı: her aralığın bitişi başlangıcından sonra olmalı.");
    expect(lastCall("PUT", /schedule/)).toBeUndefined();
  });

  it("adds time off in the shop's time", async () => {
    const user = userEvent.setup();
    server.on("POST", "/api/panel/barbers/brb-ali/time-offs", () => ({ status: 201, body: { id: "off-1", cancelledAppointmentIds: [] } }));
    renderPanel("/panel/berberler/brb-ali");

    await user.type(await screen.findByLabelText("Başlangıç"), "2030-01-10T09:00");
    await user.type(screen.getByLabelText("Bitiş"), "2030-01-10T19:00");
    await user.type(screen.getByLabelText("Açıklama (isteğe bağlı)"), "Doktor");
    await user.click(screen.getByRole("button", { name: "İzin ekle" }));

    expect(lastCall("POST", /time-offs$/)?.body).toEqual({
      startUtc: "2030-01-10T06:00:00.000Z", endUtc: "2030-01-10T16:00:00.000Z", reason: "Doktor",
    });
    expect(await screen.findByText("İzin eklendi.")).toBeInTheDocument();
  });
});

describe("what a barber sees", () => {
  beforeEach(() => {
    server.on("GET", "/api/auth/me", () => ({ body: barberMe }));
  });

  it("edits their own hours but not their profile", async () => {
    renderPanel("/panel/berberler/brb-ali");

    expect(await screen.findByRole("heading", { level: 1, name: "Saatlerim" })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Profil" })).not.toBeInTheDocument();
    const nav = screen.getByRole("navigation", { name: "Panel" });
    expect(within(nav).getByRole("link", { name: "Saatlerim" })).toHaveAttribute("href", "/panel/berberler/brb-ali");
    expect(within(nav).queryByRole("link", { name: "Hizmetler" })).not.toBeInTheDocument();
  });

  it("is told the owner's pages are not for them", async () => {
    renderPanel("/panel/hizmetler");

    expect(await screen.findByRole("alert")).toHaveTextContent("yalnızca dükkân sahibi");
  });
});

describe("services", () => {
  it("adds a service", async () => {
    const user = userEvent.setup();
    server.on("POST", "/api/panel/services", (body) => ({ status: 201, body: { id: "svc-new", ...(body as object) } }));
    renderPanel("/panel/hizmetler");

    await user.click(await screen.findByRole("button", { name: "Hizmet ekle" }));
    const sheet = screen.getByRole("dialog", { name: "Hizmet ekle" });
    await user.type(within(sheet).getByLabelText("Adı"), "Fön");
    await user.type(within(sheet).getByLabelText("Fiyat (TL)"), "150,50");
    await user.click(within(sheet).getByRole("button", { name: "Kaydet" }));

    expect(lastCall("POST", "/api/panel/services")?.body).toEqual({ name: "Fön", durationMinutes: 30, priceTry: 150.5, isActive: true });
    expect(await screen.findByRole("status")).toHaveTextContent("Fön eklendi.");
  });

  it("shows the server's rule next to the field", async () => {
    const user = userEvent.setup();
    server.on("PUT", "/api/panel/services/svc-cut", () => ({
      status: 400, body: { title: "Doğrulama hatası", errors: { durationMinutes: ["Süre 5 ile 480 dakika arasında ve 5'in katı olmalı."] } },
    }));
    renderPanel("/panel/hizmetler");

    await user.click(await screen.findByRole("button", { name: "Saç kesimi hizmetini düzenle" }));
    const sheet = screen.getByRole("dialog", { name: "Hizmeti düzenle" });
    await user.clear(within(sheet).getByLabelText("Süre (dakika)"));
    await user.type(within(sheet).getByLabelText("Süre (dakika)"), "7");
    await user.click(within(sheet).getByRole("button", { name: "Kaydet" }));

    expect(await within(sheet).findByText(/5'in katı olmalı/)).toBeInTheDocument();
    expect(within(sheet).getByLabelText("Süre (dakika)")).toHaveAccessibleDescription(/5'in katı olmalı/);
  });
});

describe("shop", () => {
  it("saves the shop's rules", async () => {
    const user = userEvent.setup();
    server.on("PUT", "/api/panel/settings/shop", (body) => ({ body }));
    renderPanel("/panel/dukkan");

    const cutoff = await screen.findByLabelText("İptal ve değişiklik süresi (saat)");
    await user.clear(cutoff);
    await user.type(cutoff, "4");
    await user.click(screen.getByRole("button", { name: "Kaydet" }));

    expect(lastCall("PUT", "/api/panel/settings/shop")?.body).toMatchObject({ name: "Moda Berber", cancellationCutoffHours: 4 });
    expect(await screen.findByText("Kaydedildi.")).toBeInTheDocument();
  });

  it("adds a holiday, confirming the bookings it cancels", async () => {
    const user = userEvent.setup();
    server.on("PUT", "/api/panel/holidays/2030-01-14", (_, url) =>
      url.search.includes("cancelConflicts=true") ? { body: { id: null, cancelledAppointmentIds: ["apt-9"] } } : conflict);
    renderPanel("/panel/dukkan");

    await user.type(await screen.findByLabelText("Tatil tarihi"), "2030-01-14");
    await user.type(screen.getByLabelText("Tatil adı"), "Bakım");
    await user.click(screen.getByRole("button", { name: "Tatil ekle" }));
    await user.click(await screen.findByRole("button", { name: "1 randevuyu iptal et ve uygula" }));

    expect(lastCall("PUT", "/api/panel/holidays/2030-01-14?cancelConflicts=true")?.body).toEqual({ name: "Bakım" });
    expect(await screen.findByText(/14 Ocak Pazartesi tatil olarak eklendi\. 1 randevu iptal edildi/)).toBeInTheDocument();
  });

  it("deletes a customer's data only after a second confirmation", async () => {
    const user = userEvent.setup();
    server.on("POST", "/api/panel/customers/anonymize", () => ({ body: { anonymizedAppointments: 3, cancelledAppointments: 1 } }));
    renderPanel("/panel/dukkan");

    await user.type(await screen.findByLabelText("Müşterinin telefonu"), "0532 111 22 33");
    await user.click(screen.getByRole("button", { name: "Verileri sil" }));
    expect(lastCall("POST", "/api/panel/customers/anonymize")).toBeUndefined();
    expect(screen.getByText(/geri alınamaz/)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Evet, kalıcı olarak sil" }));

    expect(lastCall("POST", "/api/panel/customers/anonymize")?.body).toEqual({ phone: "0532 111 22 33" });
    expect(await screen.findByText("3 randevudaki bilgiler silindi. 1 gelecek randevu iptal edildi.")).toBeInTheDocument();
  });
});

describe("barbers", () => {
  it("invites a barber and shows the link to pass on", async () => {
    const user = userEvent.setup();
    server.on("POST", "/api/panel/invites", () => ({
      status: 201, body: { inviteUrl: "http://localhost/davet/abc", expiresUtc: "2030-01-14T09:00:00Z" },
    }));
    renderPanel("/panel/berberler");

    await user.type(await screen.findByLabelText("Berberin e-postası"), "can@test.local");
    await user.click(screen.getByRole("button", { name: "Davet gönder" }));

    expect(lastCall("POST", "/api/panel/invites")?.body).toEqual({ email: "can@test.local" });
    expect(await screen.findByText("http://localhost/davet/abc")).toBeInTheDocument();
    expect(screen.getByText(/14 Ocak Pazartesi tarihine kadar/)).toBeInTheDocument();
  });

  it("explains an email that already has an account", async () => {
    const user = userEvent.setup();
    server.on("POST", "/api/panel/invites", () => ({
      status: 409, body: { title: "Bu e-posta adresiyle zaten bir hesap var.", code: "email_in_use" },
    }));
    renderPanel("/panel/berberler");

    await user.type(await screen.findByLabelText("Berberin e-postası"), "ali@test.local");
    await user.click(screen.getByRole("button", { name: "Davet gönder" }));

    expect(await screen.findByLabelText("Berberin e-postası")).toHaveAccessibleDescription("Bu e-posta adresiyle zaten bir hesap var.");
  });
});

describe("statistics", () => {
  it("turns a period into shop-local dates", () => {
    expect(rangeDates("thisMonth", "2030-01-07")).toEqual(["2030-01-01", "2030-02-01"]);
    expect(rangeDates("lastMonth", "2030-01-07")).toEqual(["2029-12-01", "2030-01-01"]);
    expect(rangeDates("thisMonth", "2030-12-31")).toEqual(["2030-12-01", "2031-01-01"]);
    expect(rangeDates("last30", "2030-01-07")).toEqual(["2029-12-09", "2030-01-08"]);
    expect(rangeDates("thisYear", "2030-01-07")).toEqual(["2030-01-01", "2031-01-01"]);
  });

  it("shows the month's figures and per-barber rows", async () => {
    const user = userEvent.setup();
    server.on("GET", "/api/panel/stats", () => ({
      body: {
        total: 40, completed: 30, noShow: 3, cancelledByCustomer: 4, cancelledByShop: 1, upcoming: 2, noShowRate: 0.0909,
        revenueTry: 10500, topServices: [{ serviceId: "svc-cut", name: "Saç kesimi", count: 25 }],
        perBarber: [{ barberId: "brb-ali", name: "Ali Usta", total: 40, completed: 30, noShow: 3 }],
      },
    }));
    renderPanel("/panel/istatistik");

    expect(await screen.findByText("%9")).toBeInTheDocument();
    expect(screen.getByText("40", { selector: "dd" })).toBeInTheDocument();
    expect(screen.getByRole("row", { name: /Ali Usta 40 30 3/ })).toBeInTheDocument();
    expect(lastCall("GET", /\/api\/panel\/stats/)?.path).toBe(
      "/api/panel/stats?from=2029-12-31T21%3A00%3A00.000Z&to=2030-01-31T21%3A00%3A00.000Z",
    );

    await user.click(screen.getByRole("radio", { name: "Geçen ay" }));
    expect(lastCall("GET", /\/api\/panel\/stats/)?.path).toContain("from=2029-11-30T21%3A00%3A00.000Z");
  });
});

describe("messages", () => {
  it("filters by delivery status", async () => {
    const user = userEvent.setup();
    server.on("GET", "/api/panel/messages", (_, url) => ({
      body: url.search.includes("Failed")
        ? [{
            id: "m1", channel: "email", to: "ayse@example.com", subject: "Randevunuz", body: "Merhaba", kind: "Confirmation",
            appointmentId: "apt-1", status: "Failed", dueUtc: "2030-01-07T08:00:00Z", sentUtc: null, attempts: 5, lastError: "SMTP 550",
          }]
        : [],
    }));
    renderPanel("/panel/mesajlar");

    expect(await screen.findByText("Bu durumda mesaj yok.")).toBeInTheDocument();
    await user.click(screen.getByRole("radio", { name: "Gönderilemeyen" }));

    expect(await screen.findByText("Gönderilemedi")).toBeInTheDocument();
    expect(screen.getByText(/SMTP 550/)).toBeInTheDocument();
    expect(lastCall("GET", /messages/)?.path).toBe("/api/panel/messages?status=Failed");
  });
});
