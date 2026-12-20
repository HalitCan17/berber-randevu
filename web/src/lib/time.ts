/**
 * Dates and times are shown in the SHOP's time zone, not the visitor's: a customer abroad booking
 * "14:30" means 14:30 at the shop. The API speaks UTC instants and yyyy-MM-dd shop-local dates.
 */

const LOCALE = "tr-TR";

/** yyyy-MM-dd of the given instant, in the shop's zone. */
export function localDate(instant: Date, timeZone: string): string {
  const parts = new Intl.DateTimeFormat("en-CA", { timeZone, year: "numeric", month: "2-digit", day: "2-digit" })
    .formatToParts(instant);
  const get = (type: string) => parts.find((p) => p.type === type)?.value ?? "";
  return `${get("year")}-${get("month")}-${get("day")}`;
}

/** Calendar arithmetic on yyyy-MM-dd strings (no time zone involved). */
export function addDays(date: string, days: number): string {
  const [y, m, d] = date.split("-").map(Number) as [number, number, number];
  return new Date(Date.UTC(y, m - 1, d + days)).toISOString().slice(0, 10);
}

/** The next `count` shop-local dates starting today. */
export function upcomingDates(now: Date, timeZone: string, count: number): string[] {
  const today = localDate(now, timeZone);
  return Array.from({ length: count }, (_, i) => addDays(today, i));
}

// A yyyy-MM-dd date formatted on its own: interpret it at UTC noon so no zone can shift the day.
const asDay = (date: string) => new Date(`${date}T12:00:00Z`);

export const formatWeekdayShort = (date: string) =>
  new Intl.DateTimeFormat(LOCALE, { weekday: "short", timeZone: "UTC" }).format(asDay(date));

export const formatDayOfMonth = (date: string) =>
  new Intl.DateTimeFormat(LOCALE, { day: "numeric", timeZone: "UTC" }).format(asDay(date));

export const formatMonth = (date: string) =>
  new Intl.DateTimeFormat(LOCALE, { month: "long", timeZone: "UTC" }).format(asDay(date));

export const formatLongDay = (date: string) =>
  new Intl.DateTimeFormat(LOCALE, { weekday: "long", day: "numeric", month: "long", timeZone: "UTC" }).format(asDay(date));

/** "14:30" in the shop's zone. */
export const formatTime = (instant: string | Date, timeZone: string) =>
  new Intl.DateTimeFormat(LOCALE, { hour: "2-digit", minute: "2-digit", hour12: false, timeZone })
    .format(typeof instant === "string" ? new Date(instant) : instant);

/** "Salı 23 Aralık, 14:30" in the shop's zone. */
export const formatWhen = (instant: string, timeZone: string) =>
  `${formatLongDay(localDate(new Date(instant), timeZone))}, ${formatTime(instant, timeZone)}`;

export const formatPrice = (try_: number) =>
  new Intl.NumberFormat(LOCALE, { style: "currency", currency: "TRY", maximumFractionDigits: 0 }).format(try_);

export const formatDuration = (minutes: number) =>
  minutes < 60 ? `${minutes} dk` : minutes % 60 === 0 ? `${minutes / 60} sa` : `${Math.floor(minutes / 60)} sa ${minutes % 60} dk`;

/** Minutes the zone is ahead of UTC at the given instant (Istanbul: 180). */
function zoneOffsetMinutes(instant: Date, timeZone: string): number {
  const parts = new Intl.DateTimeFormat("en-US", {
    timeZone, hourCycle: "h23", year: "numeric", month: "numeric", day: "numeric", hour: "numeric", minute: "numeric",
  }).formatToParts(instant);
  const get = (type: string) => Number(parts.find((p) => p.type === type)?.value);
  const asUtc = Date.UTC(get("year"), get("month") - 1, get("day"), get("hour"), get("minute"));
  return Math.round((asUtc - instant.getTime()) / 60_000);
}

/** The instant of a shop-local wall-clock time, e.g. ("2030-01-07", "10:00") in Istanbul → 07:00Z. */
export function zonedToUtc(date: string, time: string, timeZone: string): Date {
  const [y, m, d] = date.split("-").map(Number) as [number, number, number];
  const [hh, mm] = time.split(":").map(Number) as [number, number];
  const guess = Date.UTC(y, m - 1, d, hh, mm);
  // Two passes settle the offset even on a daylight-saving change day.
  let result = guess - zoneOffsetMinutes(new Date(guess), timeZone) * 60_000;
  result = guess - zoneOffsetMinutes(new Date(result), timeZone) * 60_000;
  return new Date(result);
}

/** Minutes since shop-local midnight of `date` (may be negative or past 1440 for neighbouring days). */
export function minutesIntoDay(instant: string | Date, date: string, timeZone: string): number {
  const t = typeof instant === "string" ? new Date(instant) : instant;
  return Math.round((t.getTime() - zonedToUtc(date, "00:00", timeZone).getTime()) / 60_000);
}
