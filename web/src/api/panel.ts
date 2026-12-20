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

// ---- settings (src/Berber.Api/Panel/SettingsContracts.cs) ----

export type Weekday = "Monday" | "Tuesday" | "Wednesday" | "Thursday" | "Friday" | "Saturday" | "Sunday";

export interface ScheduleWindow {
  dayOfWeek: Weekday;
  start: string; // "09:00:00", shop-local
  end: string;
}

export interface TimeOff {
  id: string;
  startUtc: string;
  endUtc: string;
  reason: string | null;
}

export interface BarberDetail {
  id: string;
  displayName: string;
  isActive: boolean;
  hasAccount: boolean;
  serviceIds: string[];
  workingHours: ScheduleWindow[];
  breaks: ScheduleWindow[];
  timeOffs: TimeOff[];
}

export interface ShopSettings {
  name: string;
  address: string | null;
  phone: string | null;
  timeZoneId: string;
  cancellationCutoffHours: number;
  bookingHorizonDays: number;
  minLeadMinutes: number;
  retentionMonths: number;
}

export interface ServiceInput {
  name: string;
  durationMinutes: number;
  priceTry: number;
  isActive: boolean;
}

export interface Holiday {
  date: string;
  name: string | null;
}

/** An applied schedule change: the new item's id and the bookings it had to cancel. */
export interface ChangeResult {
  id: string | null;
  cancelledAppointmentIds: string[];
}

export interface Stats {
  total: number;
  completed: number;
  noShow: number;
  cancelledByCustomer: number;
  cancelledByShop: number;
  upcoming: number;
  noShowRate: number;
  revenueTry: number;
  topServices: { serviceId: string; name: string; count: number }[];
  perBarber: { barberId: string; name: string; total: number; completed: number; noShow: number }[];
}

export type MessageStatus = "Pending" | "Sent" | "Failed";

export interface MessageLog {
  id: string;
  channel: string;
  to: string;
  subject: string | null;
  body: string;
  kind: string;
  appointmentId: string | null;
  status: MessageStatus;
  dueUtc: string;
  sentUtc: string | null;
  attempts: number;
  lastError: string | null;
}

const confirm = (cancelConflicts: boolean) => (cancelConflicts ? "?cancelConflicts=true" : "");

export const settingsApi = {
  shop: () => api<ShopSettings>("GET", "/api/panel/settings/shop"),
  saveShop: (shop: ShopSettings) => api<ShopSettings>("PUT", "/api/panel/settings/shop", shop, csrf),

  addService: (s: ServiceInput) => api<PanelService>("POST", "/api/panel/services", s, csrf),
  saveService: (id: string, s: ServiceInput) => api<PanelService>("PUT", `/api/panel/services/${id}`, s, csrf),

  barber: (id: string) => api<BarberDetail>("GET", `/api/panel/barbers/${id}`),
  saveBarber: (id: string, body: { displayName: string; isActive: boolean; serviceIds: string[] }, cancelConflicts: boolean) =>
    api<ChangeResult>("PUT", `/api/panel/barbers/${id}${confirm(cancelConflicts)}`, body, csrf),
  saveSchedule: (id: string, body: { workingHours: ScheduleWindow[]; breaks: ScheduleWindow[] }, cancelConflicts: boolean) =>
    api<ChangeResult>("PUT", `/api/panel/barbers/${id}/schedule${confirm(cancelConflicts)}`, body, csrf),
  addTimeOff: (id: string, body: { startUtc: string; endUtc: string; reason: string | null }, cancelConflicts: boolean) =>
    api<ChangeResult>("POST", `/api/panel/barbers/${id}/time-offs${confirm(cancelConflicts)}`, body, csrf),
  deleteTimeOff: (id: string) => api<void>("DELETE", `/api/panel/time-offs/${id}`, undefined, csrf),
  invite: (email: string) => api<{ inviteUrl: string; expiresUtc: string }>("POST", "/api/panel/invites", { email }, csrf),

  holidays: () => api<Holiday[]>("GET", "/api/panel/holidays"),
  setHoliday: (date: string, name: string | null, cancelConflicts: boolean) =>
    api<ChangeResult>("PUT", `/api/panel/holidays/${date}${confirm(cancelConflicts)}`, { name }, csrf),
  deleteHoliday: (date: string) => api<void>("DELETE", `/api/panel/holidays/${date}`, undefined, csrf),

  stats: (fromUtc: string, toUtc: string) =>
    api<Stats>("GET", `/api/panel/stats?from=${encodeURIComponent(fromUtc)}&to=${encodeURIComponent(toUtc)}`),
  messages: (status?: MessageStatus) => api<MessageLog[]>("GET", `/api/panel/messages${status ? `?status=${status}` : ""}`),
  anonymize: (phone: string) =>
    api<{ anonymizedAppointments: number; cancelledAppointments: number }>("POST", "/api/panel/customers/anonymize", { phone }, csrf),
};
