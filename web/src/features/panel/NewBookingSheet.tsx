import { useState } from "react";
import { useMutation } from "@tanstack/react-query";
import { ApiError } from "../../api/client";
import { panelApi, type PanelAppointment, type PanelBarber, type PanelService } from "../../api/panel";
import { formatDuration, zonedToUtc } from "../../lib/time";
import s from "../booking/booking.module.css";
import { Sheet } from "./Sheet";
import c from "./calendar.module.css";

type Errors = Partial<Record<"barberId" | "serviceId" | "time" | "name" | "phone" | "email", string>>;

/** A booking taken by phone or for a walk-in. Staff may book outside online hours; only clashes are refused. */
export function NewBookingSheet(props: {
  barbers: PanelBarber[];
  services: PanelService[];
  timeZone: string;
  defaults: { barberId?: string; date: string; time?: string };
  onClose: () => void;
  onBooked: (booking: PanelAppointment) => void;
}) {
  const { barbers, services, timeZone, defaults, onClose, onBooked } = props;
  const active = services.filter((x) => x.isActive);
  const [form, setForm] = useState({
    barberId: defaults.barberId ?? (barbers.length === 1 ? barbers[0]!.id : ""),
    serviceId: active.length === 1 ? active[0]!.id : "",
    date: defaults.date,
    time: defaults.time ?? "",
    name: "",
    phone: "",
    email: "",
  });
  const [errors, setErrors] = useState<Errors>({});
  const set = (key: keyof typeof form) => (e: { target: { value: string } }) => setForm({ ...form, [key]: e.target.value });

  const book = useMutation({
    mutationFn: () =>
      panelApi.book({
        barberId: form.barberId,
        serviceId: form.serviceId,
        startUtc: zonedToUtc(form.date, form.time, timeZone).toISOString(),
        name: form.name.trim(),
        phone: form.phone.trim(),
        email: form.email.trim() || null,
      }),
    onSuccess: onBooked,
    onError: (e) => {
      if (e instanceof ApiError && Object.keys(e.errors).length > 0) {
        setErrors(Object.fromEntries(Object.entries(e.errors).map(([k, v]) => [k === "startUtc" ? "time" : k, v[0]])));
      }
    },
  });
  const general =
    book.error instanceof ApiError && Object.keys(book.error.errors).length === 0
      ? book.error.title
      : book.error && !(book.error instanceof ApiError)
        ? "Randevu eklenemedi. Tekrar dene."
        : undefined;

  const submit = () => {
    const next: Errors = {};
    if (!form.barberId) next.barberId = "Berberi seç.";
    if (!form.serviceId) next.serviceId = "Hizmeti seç.";
    if (!form.date || !/^\d{2}:\d{2}$/.test(form.time)) next.time = "Tarih ve saati gir.";
    if (form.name.trim().length < 2) next.name = "Müşterinin adını yaz.";
    if (form.phone.replace(/\D/g, "").length < 10) next.phone = "Telefon numarasını yaz, örneğin 0532 123 45 67.";
    setErrors(next);
    if (Object.keys(next).length === 0) book.mutate();
  };

  const describe = (key: keyof Errors) => (errors[key] ? { "aria-invalid": true, "aria-describedby": `nb-${key}-error` } : {});
  const fieldError = (key: keyof Errors) =>
    errors[key] && (
      <p id={`nb-${key}-error`} className={s.fieldError}>
        {errors[key]}
      </p>
    );

  return (
    <Sheet title="Randevu ekle" onClose={onClose}>
      <form
        className={s.form}
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          submit();
        }}
      >
        <div className={s.field}>
          <label htmlFor="nb-barber">Berber</label>
          <select id="nb-barber" className={c.select} value={form.barberId} onChange={set("barberId")} {...describe("barberId")}>
            {barbers.length > 1 && <option value="">Seç</option>}
            {barbers.map((b) => (
              <option key={b.id} value={b.id}>
                {b.displayName}
              </option>
            ))}
          </select>
          {fieldError("barberId")}
        </div>
        <div className={s.field}>
          <label htmlFor="nb-service">Hizmet</label>
          <select id="nb-service" className={c.select} value={form.serviceId} onChange={set("serviceId")} {...describe("serviceId")}>
            {active.length > 1 && <option value="">Seç</option>}
            {active.map((x) => (
              <option key={x.id} value={x.id}>
                {x.name} ({formatDuration(x.durationMinutes)})
              </option>
            ))}
          </select>
          {fieldError("serviceId")}
        </div>
        <div className={c.pair}>
          <div className={s.field}>
            <label htmlFor="nb-date">Tarih</label>
            <input id="nb-date" type="date" value={form.date} onChange={set("date")} {...describe("time")} />
          </div>
          <div className={s.field}>
            <label htmlFor="nb-time">Saat</label>
            <input id="nb-time" type="time" step={300} value={form.time} onChange={set("time")} {...describe("time")} />
          </div>
        </div>
        {fieldError("time")}
        <div className={s.field}>
          <label htmlFor="nb-name">Müşterinin adı</label>
          <input id="nb-name" autoComplete="off" value={form.name} onChange={set("name")} {...describe("name")} />
          {fieldError("name")}
        </div>
        <div className={s.field}>
          <label htmlFor="nb-phone">Telefon</label>
          <input id="nb-phone" type="tel" autoComplete="off" value={form.phone} onChange={set("phone")} {...describe("phone")} />
          {fieldError("phone")}
        </div>
        <div className={s.field}>
          <label htmlFor="nb-email">E-posta (isteğe bağlı)</label>
          <input id="nb-email" type="email" autoComplete="off" value={form.email} onChange={set("email")} {...describe("email")} />
          {fieldError("email") ?? <p className={s.muted}>Yazarsan onay ve hatırlatma e-postayla da gider.</p>}
        </div>
        {general && (
          <p role="alert" className={s.alert}>
            {general}
          </p>
        )}
        <button type="submit" className={s.primary} disabled={book.isPending}>
          {book.isPending ? "Ekleniyor…" : "Randevuyu ekle"}
        </button>
      </form>
    </Sheet>
  );
}
