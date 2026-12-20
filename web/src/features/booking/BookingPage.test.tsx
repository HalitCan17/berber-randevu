import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter } from "react-router";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { fakeApi, type FakeApi } from "../../test/fakeApi";
import { BookingPage } from "./BookingPage";

// Monday 7 January 2030, 09:00 in Istanbul.
const NOW = new Date("2030-01-07T06:00:00Z");

const shop = {
  name: "Moda Berber", address: "Moda Cad. 12, Kadıköy", phone: "0216 555 44 33",
  timeZoneId: "Europe/Istanbul", cancellationCutoffHours: 2, bookingHorizonDays: 30,
};
const cut = { id: "svc-cut", name: "Saç kesimi", durationMinutes: 30, priceTry: 350 };
const beard = { id: "svc-beard", name: "Sakal tıraşı", durationMinutes: 20, priceTry: 200 };
const ali = { id: "brb-ali", displayName: "Ali Usta" };
const can = { id: "brb-can", displayName: "Can" };

// Free at 10:00 and 10:15 (Istanbul), 10:30 and 10:45 taken, free again at 11:00.
const slots = [
  { startUtc: "2030-01-07T07:00:00+00:00", barberIds: [ali.id, can.id] },
  { startUtc: "2030-01-07T07:15:00+00:00", barberIds: [can.id] },
  { startUtc: "2030-01-07T08:00:00+00:00", barberIds: [ali.id] },
];

function renderPage() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter>
        <BookingPage />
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
    .on("GET", "/api/public/services", () => ({ body: [cut, beard] }))
    .on("GET", "/api/public/barbers", () => ({ body: [ali, can] }))
    .on("GET", "/api/public/slots", () => ({ body: slots }));
});

async function pickServiceAndTime(user: ReturnType<typeof userEvent.setup>, time = "10:00") {
  await user.click(await screen.findByRole("radio", { name: /Saç kesimi/ }));
  await user.click(await screen.findByRole("radio", { name: time }));
}

async function fillDetails(user: ReturnType<typeof userEvent.setup>) {
  await user.type(screen.getByLabelText("Adın soyadın"), "Ayşe Yılmaz");
  await user.type(screen.getByLabelText("Telefon"), "0532 111 22 33");
  await user.type(screen.getByLabelText("E-posta"), "ayse@example.com");
  await user.click(screen.getByRole("checkbox", { name: /kişisel verilerimin/i }));
}

describe("BookingPage", () => {
  it("shows the shop and its services with duration and price", async () => {
    renderPage();

    expect(await screen.findByRole("heading", { level: 1, name: "Moda Berber" })).toBeInTheDocument();
    expect(screen.getByText("Moda Cad. 12, Kadıköy")).toBeInTheDocument();
    const service = await screen.findByRole("radio", { name: /Saç kesimi/ });
    expect(service).toHaveAccessibleName(/30 dk/);
    expect(service).toHaveAccessibleName(/350/);
  });

  it("after choosing a service, offers any barber by default and shows the day's tile wall", async () => {
    const user = userEvent.setup();
    const { container } = renderPage();

    await user.click(await screen.findByRole("radio", { name: /Saç kesimi/ }));

    expect(await screen.findByRole("radio", { name: "Fark etmez" })).toBeChecked();
    expect(screen.getByRole("radio", { name: "Ali Usta" })).not.toBeChecked();
    const wall = await screen.findByRole("radiogroup", { name: /Saat/ });
    expect(within(wall).getAllByRole("radio").map((r) => r.getAttribute("aria-label"))).toEqual(["10:00", "10:15", "11:00"]);
    expect(container.querySelectorAll("[data-taken]")).toHaveLength(2); // 10:30 and 10:45
    expect(server.calls.some((c) => c.path === "/api/public/slots?serviceId=svc-cut&barberId=any&date=2030-01-07")).toBe(true);
  });

  it("asks the server for the chosen barber and day", async () => {
    const user = userEvent.setup();
    renderPage();
    await user.click(await screen.findByRole("radio", { name: /Saç kesimi/ }));

    await user.click(await screen.findByRole("radio", { name: "Ali Usta" }));
    await user.click(screen.getByRole("radio", { name: /Sal 8/ }));

    await waitFor(() =>
      expect(server.calls.some((c) => c.path === "/api/public/slots?serviceId=svc-cut&barberId=brb-ali&date=2030-01-08")).toBe(true));
  });

  it("books the chosen time and shows the confirmation with the manage link", async () => {
    server.on("POST", "/api/public/appointments", () => ({
      status: 201,
      body: {
        id: "apt-1", manageToken: "secret-token", startUtc: "2030-01-07T07:00:00+00:00",
        endUtc: "2030-01-07T07:30:00+00:00", barberName: "Can", serviceName: "Saç kesimi",
      },
    }));
    const user = userEvent.setup();
    renderPage();

    await pickServiceAndTime(user);
    expect(screen.getByRole("status")).toHaveTextContent(/Saç kesimi.*10:00/);
    await fillDetails(user);
    await user.click(screen.getByRole("button", { name: "Randevuyu al" }));

    expect(await screen.findByRole("heading", { name: "Randevun alındı" })).toBeInTheDocument();
    expect(screen.getByText(/Can/)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Randevunu yönet/ })).toHaveAttribute("href", "/randevu/secret-token");
    const booking = server.calls.find((c) => c.method === "POST")!;
    expect(booking.body).toEqual({
      serviceId: "svc-cut", barberId: null, startUtc: "2030-01-07T07:00:00.000Z",
      name: "Ayşe Yılmaz", phone: "0532 111 22 33", email: "ayse@example.com", kvkkConsent: true,
    });
  });

  it("checks the form before sending", async () => {
    const user = userEvent.setup();
    renderPage();
    await pickServiceAndTime(user);

    await user.click(screen.getByRole("button", { name: "Randevuyu al" }));

    expect(screen.getByLabelText("Adın soyadın")).toHaveAccessibleDescription(/adını yaz/i);
    expect(screen.getByRole("checkbox", { name: /kişisel verilerimin/i })).toHaveAccessibleDescription(/onay/i);
    expect(server.calls.some((c) => c.method === "POST")).toBe(false);
  });

  it("shows the server's message next to the field it is about", async () => {
    server.on("POST", "/api/public/appointments", () => ({
      status: 400,
      body: { title: "One or more validation errors occurred.", errors: { phone: ["Geçerli bir telefon numarası girin."] } },
    }));
    const user = userEvent.setup();
    renderPage();
    await pickServiceAndTime(user);
    await fillDetails(user);

    await user.click(screen.getByRole("button", { name: "Randevuyu al" }));

    await waitFor(() => expect(screen.getByLabelText("Telefon")).toHaveAccessibleDescription("Geçerli bir telefon numarası girin."));
  });

  it("when the time was just taken, says so, refreshes the wall and clears the choice", async () => {
    server.on("POST", "/api/public/appointments", () => ({
      status: 409, body: { title: "Bu saat az önce doldu. Lütfen başka bir saat seçin.", code: "slot_taken" },
    }));
    const user = userEvent.setup();
    renderPage();
    await pickServiceAndTime(user);
    await fillDetails(user);
    const slotFetches = () => server.calls.filter((c) => c.path.startsWith("/api/public/slots")).length;
    const before = slotFetches();

    await user.click(screen.getByRole("button", { name: "Randevuyu al" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("Bu saat az önce doldu");
    await waitFor(() => expect(slotFetches()).toBeGreaterThan(before));
    expect(screen.getByRole("radio", { name: "10:00" })).not.toBeChecked();
    expect(screen.getByLabelText("Adın soyadın")).toHaveValue("Ayşe Yılmaz"); // typed details are kept
  });

  it("explains when the day has no free time", async () => {
    server.on("GET", "/api/public/slots", () => ({ body: [] }));
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("radio", { name: /Saç kesimi/ }));

    expect(await screen.findByText(/Bu gün boş saat kalmadı/)).toBeInTheDocument();
  });
});
