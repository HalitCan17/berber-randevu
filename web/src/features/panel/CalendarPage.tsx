import { useMemo, useState, type CSSProperties, type MouseEvent } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { bookingApi } from "../../api/booking";
import { panelApi, type PanelAppointment, type PanelBarber } from "../../api/panel";
import { addDays, formatLongDay, formatTime, localDate, minutesIntoDay, zonedToUtc } from "../../lib/time";
import s from "../booking/booking.module.css";
import { AppointmentSheet, statusLabel } from "./AppointmentSheet";
import { NewBookingSheet } from "./NewBookingSheet";
import { useMe } from "./PanelLayout";
import c from "./calendar.module.css";

const PX_PER_MIN = 1.6; // a quarter hour is a 24px tile
const cancelled = (a: PanelAppointment) => a.status === "CancelledByCustomer" || a.status === "CancelledByShop";
const pad = (n: number) => String(n).padStart(2, "0");
const clock = (minutes: number) => `${pad(Math.floor(minutes / 60))}:${pad(minutes % 60)}`;

/** One day, one column per chair: what the shop's day looks like at a glance. */
export function CalendarPage() {
  const me = useMe();
  const queryClient = useQueryClient();
  const shop = useQuery({ queryKey: ["shop"], queryFn: bookingApi.shop });
  const tz = shop.data?.timeZoneId ?? "Europe/Istanbul";
  const today = localDate(new Date(), tz);

  const [date, setDate] = useState<string>();
  const day = date ?? today;
  const [showCancelled, setShowCancelled] = useState(false);
  const [openId, setOpenId] = useState<string>();
  const [newBooking, setNewBooking] = useState<{ barberId?: string; time?: string }>();
  const [notice, setNotice] = useState<string>();

  const from = zonedToUtc(day, "00:00", tz).toISOString();
  const to = zonedToUtc(addDays(day, 1), "00:00", tz).toISOString();
  const barbers = useQuery({ queryKey: ["panel", "barbers"], queryFn: panelApi.barbers });
  const services = useQuery({ queryKey: ["panel", "services"], queryFn: panelApi.services });
  const appointments = useQuery({
    queryKey: ["panel", "appointments", from],
    queryFn: () => panelApi.appointments(from, to),
    enabled: !!shop.data,
    refetchInterval: 60_000, // online bookings arrive while the page is open
  });

  const list = appointments.data ?? [];
  const visible = showCancelled ? list : list.filter((a) => !cancelled(a));
  const cancelledCount = list.filter(cancelled).length;
  const activeCount = list.filter((a) => !cancelled(a)).length;

  // Active chairs, plus any inactive barber who still has something on this day.
  const columns = useMemo<PanelBarber[]>(
    () => (barbers.data ?? []).filter((b) => b.isActive || list.some((a) => a.barberId === b.id)),
    [barbers.data, list],
  );

  // Show the working day, stretched to fit anything booked outside it.
  const [startMin, endMin] = useMemo(() => {
    let start = 9 * 60;
    let end = 20 * 60;
    for (const a of visible) {
      start = Math.min(start, Math.floor(Math.max(0, minutesIntoDay(a.startUtc, day, tz)) / 60) * 60);
      end = Math.max(end, Math.ceil(Math.min(1440, minutesIntoDay(a.endUtc, day, tz)) / 60) * 60);
    }
    return [start, end];
  }, [visible, day, tz]);
  const hours = Array.from({ length: (endMin - startMin) / 60 }, (_, i) => startMin + i * 60);
  const nowMin = day === today ? minutesIntoDay(new Date(), day, tz) : undefined;

  const go = (next: string) => {
    setDate(next);
    setNotice(undefined);
  };
  const refresh = (message: string) => {
    void queryClient.invalidateQueries({ queryKey: ["panel", "appointments"] });
    void queryClient.invalidateQueries({ queryKey: ["slots"] });
    setNotice(message);
  };

  const pickTime = (barberId: string) => (e: MouseEvent<HTMLDivElement>) => {
    if (e.target !== e.currentTarget) return; // a click on a booking opens that booking instead
    const y = e.clientY - e.currentTarget.getBoundingClientRect().top;
    const minutes = startMin + Math.floor(y / PX_PER_MIN / 15) * 15;
    setNewBooking({ barberId, time: clock(minutes) });
  };

  const open = list.find((a) => a.id === openId);

  return (
    <main className={c.page}>
      <div className={c.toolbar}>
        <div className={c.dayNav}>
          <button type="button" className={c.navButton} aria-label="Önceki gün" onClick={() => go(addDays(day, -1))}>
            ‹
          </button>
          <button type="button" className={c.navButton} aria-label="Sonraki gün" onClick={() => go(addDays(day, 1))}>
            ›
          </button>
          <h1 className={c.dayTitle}>{formatLongDay(day)}</h1>
          {day !== today && (
            <button type="button" className={c.quiet} onClick={() => go(today)}>
              Bugün
            </button>
          )}
          <label className={c.dateJump}>
            <span className="visually-hidden">Tarihe git</span>
            <input type="date" value={day} onChange={(e) => e.target.value && go(e.target.value)} />
          </label>
        </div>
        <div className={c.dayNav}>
          <span className={c.count}>
            {appointments.isPending ? "Yükleniyor…" : activeCount === 0 ? "Randevu yok" : `${activeCount} randevu`}
          </span>
          {cancelledCount > 0 && (
            <label className={c.toggle}>
              <input type="checkbox" checked={showCancelled} onChange={(e) => setShowCancelled(e.target.checked)} />
              İptal edilenleri göster ({cancelledCount})
            </label>
          )}
          <button type="button" className={s.primary} onClick={() => setNewBooking({ barberId: me.barberId ?? undefined })}>
            Randevu ekle
          </button>
        </div>
      </div>

      <p role="status" className={notice ? c.notice : c.noticeEmpty}>
        {notice}
      </p>
      {appointments.isError && (
        <p role="alert" className={s.alert}>
          Randevular yüklenemedi. Sayfayı yenileyip tekrar dene.
        </p>
      )}

      {barbers.data && columns.length === 0 ? (
        <p className={s.empty}>
          {me.role === "Owner"
            ? "Henüz berber yok. Berberlerini davet ettiğinde koltukları burada görünecek."
            : "Hesabın henüz bir koltuğa bağlı değil. Dükkân sahibiyle konuş."}
        </p>
      ) : (
        <div className={c.scroller}>
          <div className={c.grid} style={{ "--cols": columns.length } as CSSProperties}>
            <div className={c.corner} aria-hidden="true" />
            {columns.map((b) => (
              <div key={b.id} className={c.chairHead}>
                {b.displayName}
                {!b.isActive && <span className={c.hint}> (pasif)</span>}
              </div>
            ))}

            <div className={c.axis} style={{ height: (endMin - startMin) * PX_PER_MIN }} aria-hidden="true">
              {hours.map((h) => (
                <span key={h} style={{ top: (h - startMin) * PX_PER_MIN }}>
                  {clock(h)}
                </span>
              ))}
            </div>

            {columns.map((b) => (
              <div
                key={b.id}
                className={c.chair}
                style={{ height: (endMin - startMin) * PX_PER_MIN }}
                onClick={pickTime(b.id)}
                title="Boş bir yere tıklayıp o saate randevu ekleyebilirsin"
                role="group"
                aria-label={b.displayName}
              >
                {visible
                  .filter((a) => a.barberId === b.id)
                  .map((a) => {
                    const top = (minutesIntoDay(a.startUtc, day, tz) - startMin) * PX_PER_MIN;
                    const height = Math.max(22, (new Date(a.endUtc).getTime() - new Date(a.startUtc).getTime()) / 60_000 * PX_PER_MIN - 2);
                    return (
                      <button
                        key={a.id}
                        type="button"
                        className={c.booking}
                        data-status={a.status}
                        data-open={a.id === openId || undefined}
                        style={{ top, height }}
                        onClick={() => setOpenId(a.id)}
                        aria-label={`${formatTime(a.startUtc, tz)} ${a.customerName}, ${a.serviceName}, ${statusLabel[a.status]}`}
                      >
                        <span className={c.bookingLine}>
                          <span className={c.bookingTime}>{formatTime(a.startUtc, tz)}</span>{" "}
                          <span className={c.bookingName}>{a.customerName}</span>
                        </span>
                        <span className={c.bookingService}>
                          {a.serviceName}
                          {a.status !== "Booked" && `, ${statusLabel[a.status].toLocaleLowerCase("tr")}`}
                        </span>
                      </button>
                    );
                  })}
                {nowMin !== undefined && nowMin >= startMin && nowMin <= endMin && (
                  <span className={c.now} style={{ top: (nowMin - startMin) * PX_PER_MIN }} aria-hidden="true" />
                )}
              </div>
            ))}
          </div>
        </div>
      )}

      {open && (
        <AppointmentSheet
          appointment={open}
          timeZone={tz}
          onClose={() => setOpenId(undefined)}
          onChanged={(message) => {
            setOpenId(undefined);
            refresh(message);
          }}
        />
      )}

      {newBooking && barbers.data && services.data && (
        <NewBookingSheet
          barbers={barbers.data.filter((b) => b.isActive)}
          services={services.data}
          timeZone={tz}
          defaults={{ ...newBooking, date: day }}
          onClose={() => setNewBooking(undefined)}
          onBooked={(booking) => {
            setNewBooking(undefined);
            const bookedDay = localDate(new Date(booking.startUtc), tz);
            if (bookedDay !== day) setDate(bookedDay);
            refresh(`${booking.customerName} için ${formatLongDay(bookedDay)} ${formatTime(booking.startUtc, tz)} randevusu eklendi.`);
          }}
        />
      )}
    </main>
  );
}
