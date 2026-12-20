import { api } from "./client";

// Shapes of the manage-by-link API (src/Berber.Api/Manage/ManageContracts.cs).

export type AppointmentStatus = "Booked" | "Completed" | "NoShow" | "CancelledByCustomer" | "CancelledByShop";

export interface ManagedAppointment {
  id: string;
  status: AppointmentStatus;
  startUtc: string;
  endUtc: string;
  serviceId: string;
  serviceName: string;
  barberId: string;
  barberName: string;
  wasAnyBarber: boolean;
  customerName: string;
  canChange: boolean; // false once the cancellation cutoff has passed
  cancellationCutoffHours: number;
  shopPhone: string | null;
}

const base = (token: string) => `/api/manage/${encodeURIComponent(token)}`;

export const manageApi = {
  get: (token: string) => api<ManagedAppointment>("GET", base(token)),
  slots: (token: string, date: string) => api<{ startUtc: string }[]>("GET", `${base(token)}/slots?date=${date}`),
  cancel: (token: string) => api<ManagedAppointment>("POST", `${base(token)}/cancel`),
  reschedule: (token: string, startUtc: string) =>
    api<ManagedAppointment>("POST", `${base(token)}/reschedule`, { startUtc }),
};
