import { api } from "./client";
import type { AppointmentStatus } from "./manage";

// Shapes of the staff API (src/Berber.Api/Auth/AuthContracts.cs, Panel/PanelContracts.cs).
// Every unsafe call sends the anti-forgery token.

export interface Me {
  email: string;
  role: "Owner" | "Barber";
  barberId: string | null;
}

export interface InviteInfo {
  email: string;
  expiresUtc: string;
}

export interface PanelBarber {
  id: string;
  displayName: string;
  isActive: boolean;
}

export interface PanelService {
  id: string;
  name: string;
  durationMinutes: number;
  priceTry: number;
  isActive: boolean;
}

export interface PanelAppointment {
  id: string;
  barberId: string;
  barberName: string;
  serviceId: string;
  serviceName: string;
  startUtc: string;
  endUtc: string;
  status: AppointmentStatus;
  customerName: string;
  customerPhone: string;
  customerEmail: string | null;
  wasAnyBarber: boolean;
}

export interface ManualBooking {
  serviceId: string;
  barberId: string;
  startUtc: string;
  name: string;
  phone: string;
  email: string | null;
}

const csrf = { csrf: true };

export const authApi = {
  me: () => api<Me>("GET", "/api/auth/me"),
  login: (email: string, password: string) => api<Me>("POST", "/api/auth/login", { email, password }, csrf),
  logout: () => api<void>("POST", "/api/auth/logout", undefined, csrf),
  invite: (token: string) => api<InviteInfo>("GET", `/api/auth/invites/${encodeURIComponent(token)}`),
  acceptInvite: (token: string, displayName: string, password: string) =>
    api<Me>("POST", "/api/auth/accept-invite", { token, displayName, password }, csrf),
};

export const panelApi = {
  barbers: () => api<PanelBarber[]>("GET", "/api/panel/barbers"),
  services: () => api<PanelService[]>("GET", "/api/panel/services"),
  appointments: (fromUtc: string, toUtc: string) =>
    api<PanelAppointment[]>("GET", `/api/panel/appointments?from=${encodeURIComponent(fromUtc)}&to=${encodeURIComponent(toUtc)}`),
  setStatus: (id: string, status: AppointmentStatus) =>
    api<PanelAppointment>("PATCH", `/api/panel/appointments/${id}/status`, { status }, csrf),
  book: (booking: ManualBooking) => api<PanelAppointment>("POST", "/api/panel/appointments", booking, csrf),
};
