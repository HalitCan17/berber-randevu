import { api } from "./client";

// Shapes of the public booking API (src/Berber.Api/Booking/BookingContracts.cs).

export interface Shop {
  name: string;
  address: string | null;
  phone: string | null;
  timeZoneId: string;
  cancellationCutoffHours: number;
  bookingHorizonDays: number;
}

export interface Service {
  id: string;
  name: string;
  durationMinutes: number;
  priceTry: number;
}

export interface Barber {
  id: string;
  displayName: string;
}

export interface Slot {
  startUtc: string;
  barberIds: string[];
}

export interface BookingRequest {
  serviceId: string;
  barberId: string | null; // null = any barber
  startUtc: string;
  name: string;
  phone: string;
  email: string;
  kvkkConsent: boolean;
}

export interface BookingConfirmation {
  id: string;
  manageToken: string;
  startUtc: string;
  endUtc: string;
  barberName: string;
  serviceName: string;
}

export const bookingApi = {
  shop: () => api<Shop>("GET", "/api/public/shop"),
  services: () => api<Service[]>("GET", "/api/public/services"),
  barbers: (serviceId: string) => api<Barber[]>("GET", `/api/public/barbers?serviceId=${serviceId}`),
  slots: (serviceId: string, barberId: string | null, date: string) =>
    api<Slot[]>("GET", `/api/public/slots?serviceId=${serviceId}&barberId=${barberId ?? "any"}&date=${date}`),
  book: (request: BookingRequest) => api<BookingConfirmation>("POST", "/api/public/appointments", request),
};
