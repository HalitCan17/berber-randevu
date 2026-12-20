import { useMemo, useRef, useState } from "react";
import { Link, useParams } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { bookingApi, type Shop } from "../../api/booking";
import { ApiError } from "../../api/client";
import { manageApi, type ManagedAppointment } from "../../api/manage";
import { formatLongDay, formatTime, localDate, upcomingDates } from "../../lib/time";
import { ShopSign } from "../booking/ShopSign";
import { DayPicker } from "../booking/DayPicker";
import { SlotWall } from "../booking/SlotWall";
import s from "../booking/booking.module.css";
import m from "./manage.module.css";

/** The page behind the link in the confirmation message: see the booking, move it or cancel it. */
export function ManagePage() {
  const { token = "" } = useParams();
  const queryClient = useQueryClient();
  const shop = useQuery({ queryKey: ["shop"], queryFn: bookingApi.shop });
  const appointment = useQuery({ queryKey: ["manage", token], queryFn: () => manageApi.get(token) });

  const [mode, setMode] = useState<"view" | "cancel" | "move">("view");
  const [notice, setNotice] = useState<string>();
  const [error, setError] = useState<string>();

  const done = (next: ManagedAppointment, message: string) => {
    queryClient.setQueryData(["manage", token], next);
    void queryClient.invalidateQueries({ queryKey: ["slots"] }); // the booking page's walls are stale now
    setMode("view");
    setError(undefined);
    setNotice(message);
  };

  const onError = (e: Error) => {
    if (e instanceof ApiError && (e.code === "cutoff_passed" || e.code === "not_active")) {
      void appointment.refetch(); // the page then explains the new state itself
      setMode("view");
    }
    setError(e instanceof ApiError ? e.title : "Beklenmeyen bir hata oluştu. Tekrar dene.");
  };

  const cancel = useMutation({
    mutationFn: () => manageApi.cancel(token),
    onSuccess: (next) => done(next, "Randevun iptal edildi. İstersen yeni bir randevu alabilirsin."),
    onError,
  });

  if (appointment.isError) {
    const notFound = appointment.error instanceof ApiError && appointment.error.status === 404;
    return (
      <div className={s.page}>
        {shop.data && <ShopSign shop={shop.data} />}
        <main className={m.panel}>
          <h2>{notFound ? "Bu bağlantıyla bir randevu bulunamadı" : "Randevu yüklenemedi"}</h2>
          <p>
            {notFound
              ? "Bağlantı eksik kopyalanmış olabilir. Onay mesajındaki bağlantıyı tekrar açmayı dene."
              : "Sayfayı yenileyip tekrar dene."}
          </p>
          <Link className={s.primaryLink} to="/">
            Yeni randevu al
          </Link>
        </main>
      </div>
    );
  }

  if (!appointment.data || !shop.data) {
    return (
      <div className={s.page}>
        <div className={s.signPlaceholder} aria-busy="true" />
      </div>
    );
  }

  const a = appointment.data;
  const tz = shop.data.timeZoneId;
  const active = a.status === "Booked";

  return (
    <div className={s.page}>
      <title>{`Randevun, ${shop.data.name}`}</title>
      <ShopSign shop={shop.data} />
      <main className={m.panel}>
        <h2>Randevun</h2>
        <Ticket appointment={a} timeZone={tz} />

        <p role="status" className={notice ? m.notice : undefined}>
          {notice}
        </p>
        {error && (
          <p role="alert" className={s.alert}>
            {error}
          </p>
        )}

        {/* right after cancelling, the notice above already says it */}
        {!(notice && !active) && <StatusNote appointment={a} />}

        {active && a.canChange && mode === "view" && (
          <div className={m.actions}>
            <button type="button" className={s.primary} onClick={() => (setMode("move"), setNotice(undefined), setError(undefined))}>
              Saati değiştir
            </button>
            <button type="button" className={m.quiet} onClick={() => (setMode("cancel"), setNotice(undefined), setError(undefined))}>
              Randevuyu iptal et
            </button>
          </div>
        )}

        {active && a.canChange && mode === "cancel" && (
          <div className={m.confirm}>
            <p>
              {formatLongDay(localDate(new Date(a.startUtc), tz))} {formatTime(a.startUtc, tz)} randevun iptal edilecek. Emin
              misin?
            </p>
            <div className={m.actions}>
              <button type="button" className={m.danger} disabled={cancel.isPending} onClick={() => cancel.mutate()}>
                {cancel.isPending ? "İptal ediliyor…" : "Evet, iptal et"}
              </button>
              <button type="button" className={m.quiet} onClick={() => setMode("view")}>
                Vazgeç
              </button>
            </div>
          </div>
        )}

        {active && a.canChange && mode === "move" && (
          <MovePicker
            token={token}
            appointment={a}
            shop={shop.data}
            onMoved={(next) =>
              done(next, `Randevun ${formatLongDay(localDate(new Date(next.startUtc), tz))} ${formatTime(next.startUtc, tz)} saatine taşındı.`)
            }
            onError={onError}
            onClose={() => setMode("view")}
          />
        )}

        {!active && (
          <Link className={s.primaryLink} to="/">
            Yeni randevu al
          </Link>
        )}
      </main>
    </div>
  );
}

function Ticket({ appointment: a, timeZone }: { appointment: ManagedAppointment; timeZone: string }) {
  return (
    <div className={s.ticket} data-inactive={a.status !== "Booked" || undefined}>
      <p className={s.ticketDay}>{formatLongDay(localDate(new Date(a.startUtc), timeZone))}</p>
      <p className={s.ticketTime}>{formatTime(a.startUtc, timeZone)}</p>
      <p>
        {a.serviceName}, {a.barberName}
      </p>
    </div>
  );
}

function StatusNote({ appointment: a }: { appointment: ManagedAppointment }) {
  const phone = a.shopPhone && <a href={`tel:${a.shopPhone.replace(/[^\d+]/g, "")}`}>{a.shopPhone}</a>;
  switch (a.status) {
    case "CancelledByCustomer":
      return <p>Bu randevuyu iptal ettin.</p>;
    case "CancelledByShop":
      return <p>Dükkân bu randevuyu iptal etti. Sana uygun başka bir saat seçebilirsin.</p>;
    case "Completed":
    case "NoShow":
      return <p>Bu randevunun zamanı geçti.</p>;
    case "Booked":
      return a.canChange ? (
        <p className={s.muted}>
          Randevudan {a.cancellationCutoffHours} saat öncesine kadar saatini değiştirebilir ya da iptal edebilirsin.
        </p>
      ) : (
        <p>
          Randevuna {a.cancellationCutoffHours} saatten az kaldığı için değişiklik online yapılamıyor.{" "}
          {phone ? <>Bir şey değiştirmen gerekirse dükkânı ara: {phone}</> : "Bir şey değiştirmen gerekirse dükkânı ara."}
        </p>
      );
  }
}

function MovePicker(props: {
  token: string;
  appointment: ManagedAppointment;
  shop: Shop;
  onMoved: (next: ManagedAppointment) => void;
  onError: (e: Error) => void;
  onClose: () => void;
}) {
  const { token, appointment: a, shop, onMoved, onError, onClose } = props;
  const queryClient = useQueryClient();
  const tz = shop.timeZoneId;
  const bookedDay = localDate(new Date(a.startUtc), tz);

  const dates = useMemo(() => {
    const list = upcomingDates(new Date(), tz, Math.min(shop.bookingHorizonDays + 1, 31));
    return list.includes(bookedDay) ? list : [bookedDay, ...list].sort();
  }, [tz, shop.bookingHorizonDays, bookedDay]);

  const [day, setDay] = useState(bookedDay);
  const [start, setStart] = useState<string>();
  const [wallMessage, setWallMessage] = useState<string>();
  const actionsRef = useRef<HTMLDivElement>(null);

  const slots = useQuery({
    queryKey: ["manage-slots", token, day],
    queryFn: async () => (await manageApi.slots(token, day)).map((x) => ({ startUtc: x.startUtc, barberIds: [] })),
  });

  const move = useMutation({
    mutationFn: (startUtc: string) => manageApi.reschedule(token, startUtc),
    onSuccess: onMoved,
    onError: (e) => {
      if (e instanceof ApiError && e.code === "slot_taken") {
        setStart(undefined);
        setWallMessage(e.title);
        void queryClient.invalidateQueries({ queryKey: ["manage-slots", token] });
        return;
      }
      onError(e);
    },
  });

  return (
    <section className={m.move} aria-labelledby="move-title">
      <h3 id="move-title">Yeni saat seç</h3>
      <DayPicker
        dates={dates}
        value={day}
        onChange={(d) => {
          setDay(d);
          setStart(undefined);
          setWallMessage(undefined);
        }}
      />
      <SlotWall
        slots={slots.data}
        loading={slots.isPending}
        failed={slots.isError}
        timeZone={tz}
        value={start}
        message={wallMessage}
        dayLabel={formatLongDay(day)}
        anyBarber
        current={a.startUtc}
        onChange={(next) => {
          setStart(next);
          setWallMessage(undefined);
          // on a phone the confirm button sits below a long wall
          requestAnimationFrame(() => actionsRef.current?.scrollIntoView({ behavior: "smooth", block: "nearest" }));
        }}
      />
      <div className={m.actions} ref={actionsRef}>
        <button type="button" className={s.primary} disabled={!start || move.isPending} onClick={() => start && move.mutate(start)}>
          {move.isPending ? "Taşınıyor…" : "Yeni saati onayla"}
        </button>
        <button type="button" className={m.quiet} onClick={onClose}>
          Vazgeç
        </button>
      </div>
    </section>
  );
}
