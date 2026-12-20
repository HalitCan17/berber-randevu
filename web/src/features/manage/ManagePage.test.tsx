import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter, Route, Routes } from "react-router";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { fakeApi, type FakeApi } from "../../test/fakeApi";
import { ManagePage } from "./ManagePage";

// Monday 7 January 2030, 09:00 in Istanbul. The booking is Tuesday 8 January, 14:00.
const NOW = new Date("2030-01-07T06:00:00Z");
const TOKEN = "tok-123";

const shop = {
  name: "Moda Berber", address: "Moda Cad. 12, Kadıköy", phone: "0216 555 44 33",
  timeZoneId: "Europe/Istanbul", cancellationCutoffHours: 2, bookingHorizonDays: 30,
};
const booking = {
  id: "apt-1", status: "Booked", startUtc: "2030-01-08T11:00:00+00:00", endUtc: "2030-01-08T11:30:00+00:00",
  serviceId: "svc-cut", serviceName: "Saç kesimi", barberId: "brb-ali", barberName: "Ali Usta",
  wasAnyBarber: false, customerName: "Ayşe Yılmaz", canChange: true, cancellationCutoffHours: 2,
  shopPhone: "0216 555 44 33",
};
// On the booking's day: 13:45 free, 14:00 is the booking itself, 14:15 free, 14:30 taken, 14:45 free.
const slots = [
  { startUtc: "2030-01-08T10:45:00+00:00" },
  { startUtc: "2030-01-08T11:00:00+00:00" },
  { startUtc: "2030-01-08T11:15:00+00:00" },
  { startUtc: "2030-01-08T11:45:00+00:00" },
];

function renderPage() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[`/randevu/${TOKEN}`]}>
        <Routes>
          <Route path="/randevu/:token" element={<ManagePage />} />
        </Routes>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

let server: FakeApi;

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(NOW);
  server = fakeApi()
    .on("GET", "/api/public/shop", () => ({ body: shop }))
    .on("GET", `/api/manage/${TOKEN}`, () => ({ body: booking }))
    .on("GET", `/api/manage/${TOKEN}/slots`, () => ({ body: slots }));
});

describe("ManagePage", () => {
  it("shows the booking", async () => {
    renderPage();

    expect(await screen.findByRole("heading", { level: 1, name: "Moda Berber" })).toBeInTheDocument();
    expect(await screen.findByText("14:00")).toBeInTheDocument();
    expect(screen.getByText(/8 Ocak Salı/)).toBeInTheDocument();
    expect(screen.getByText(/Saç kesimi, Ali Usta/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Saati değiştir" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Randevuyu iptal et" })).toBeInTheDocument();
  });

  it("cancels only after a second confirmation", async () => {
    const user = userEvent.setup();
    server.on("POST", `/api/manage/${TOKEN}/cancel`, () => ({ body: { ...booking, status: "CancelledByCustomer", canChange: false } }));
    renderPage();

    await user.click(await screen.findByRole("button", { name: "Randevuyu iptal et" }));
    expect(server.calls.some((c) => c.method === "POST")).toBe(false);

    await user.click(screen.getByRole("button", { name: "Evet, iptal et" }));

    expect(await screen.findByRole("status")).toHaveTextContent(/iptal edildi/);
    expect(screen.queryByRole("button", { name: "Saati değiştir" })).not.toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Yeni randevu al" })).toHaveAttribute("href", "/");
  });

  it("moves the booking to a new time on the same wall", async () => {
    const user = userEvent.setup();
    server.on("POST", `/api/manage/${TOKEN}/reschedule`, (body) => ({
      body: { ...booking, startUtc: (body as { startUtc: string }).startUtc },
    }));
    const { container } = renderPage();

    await user.click(await screen.findByRole("button", { name: "Saati değiştir" }));

    // Starts on the booking's own day; its present time is shown but can't be picked again.
    const wall = await screen.findByRole("radiogroup", { name: /Saat/ });
    expect(server.calls.map((c) => c.path)).toContain(`/api/manage/${TOKEN}/slots?date=2030-01-08`);
    expect(within(wall).queryByRole("radio", { name: "14:00" })).not.toBeInTheDocument();
    expect(container.querySelector("[data-current]")).toHaveTextContent("14:00");

    const confirm = screen.getByRole("button", { name: "Yeni saati onayla" });
    expect(confirm).toBeDisabled();
    await user.click(within(wall).getByRole("radio", { name: "14:15" }));
    await user.click(confirm);

    expect(server.calls.at(-1)).toMatchObject({ method: "POST", body: { startUtc: "2030-01-08T11:15:00.000Z" } });
    expect(await screen.findByRole("status")).toHaveTextContent(/14:15/);
    expect(screen.queryByRole("radiogroup", { name: /Saat/ })).not.toBeInTheDocument();
  });

  it("when the new time was just taken, says so and lets you pick again", async () => {
    const user = userEvent.setup();
    server.on("POST", `/api/manage/${TOKEN}/reschedule`, () => ({
      status: 409, body: { title: "Bu saat uygun değil. Lütfen başka bir saat seçin.", code: "slot_taken" },
    }));
    renderPage();

    await user.click(await screen.findByRole("button", { name: "Saati değiştir" }));
    await user.click(await screen.findByRole("radio", { name: "14:15" }));
    await user.click(screen.getByRole("button", { name: "Yeni saati onayla" }));

    expect(await screen.findByRole("alert")).toHaveTextContent(/Bu saat uygun değil/);
    expect(screen.getByRole("radio", { name: "14:15" })).not.toBeChecked();
  });

  it("explains that changes go through the shop once the cutoff has passed", async () => {
    server.on("GET", `/api/manage/${TOKEN}`, () => ({ body: { ...booking, canChange: false } }));
    renderPage();

    const note = await screen.findByText(/2 saatten az kaldığı/);
    expect(within(note).getByRole("link", { name: "0216 555 44 33" })).toHaveAttribute("href", "tel:02165554433");
    expect(screen.queryByRole("button", { name: "Saati değiştir" })).not.toBeInTheDocument();
  });

  it("says when the shop cancelled the booking", async () => {
    server.on("GET", `/api/manage/${TOKEN}`, () => ({ body: { ...booking, status: "CancelledByShop", canChange: false } }));
    renderPage();

    expect(await screen.findByText(/Dükkân bu randevuyu iptal etti/)).toBeInTheDocument();
  });

  it("says when the link matches no booking", async () => {
    server.on("GET", `/api/manage/${TOKEN}`, () => ({ status: 404 }));
    renderPage();

    expect(await screen.findByRole("heading", { name: /randevu bulunamadı/i })).toBeInTheDocument();
  });
});
