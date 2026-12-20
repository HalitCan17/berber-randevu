import { useState } from "react";
import { Link, useParams } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { bookingApi } from "../../../api/booking";
import { panelApi, settingsApi, type BarberDetail, type ScheduleWindow, type Weekday } from "../../../api/panel";
import { formatTime, formatWhen, zonedToUtc } from "../../../lib/time";
import s from "../../booking/booking.module.css";
import c from "../calendar.module.css";
import { useMe } from "../PanelLayout";
import { Field } from "./Field";
import { cancelledNote, useGuardedChange } from "./guardedChange";
import st from "./settings.module.css";

const DAYS: { key: Weekday; name: string }[] = [
  { key: "Monday", name: "Pazartesi" },
  { key: "Tuesday", name: "Salı" },
  { key: "Wednesday", name: "Çarşamba" },
  { key: "Thursday", name: "Perşembe" },
  { key: "Friday", name: "Cuma" },
  { key: "Saturday", name: "Cumartesi" },
  { key: "Sunday", name: "Pazar" },
];

/** A barber's profile, weekly hours and time off. The owner edits anyone; a barber edits their own hours. */
export function BarberPage() {
  const { id = "" } = useParams();
  const me = useMe();
  const barber = useQuery({ queryKey: ["panel", "barber", id], queryFn: () => settingsApi.barber(id) });
  const shop = useQuery({ queryKey: ["shop"], queryFn: bookingApi.shop });
  const tz = shop.data?.timeZoneId ?? "Europe/Istanbul";
  const owner = me.role === "Owner";

  if (barber.isError) {
    return (
      <main className={st.page}>
        <p role="alert" className={s.alert}>
          Berber bulunamadı ya da bu sayfayı görme yetkin yok.
        </p>
      </main>
    );
  }
  if (!barber.data) return <main className={st.page} aria-busy="true" />;

  const b = barber.data;
  return (
    <main className={st.page}>
      <title>{b.displayName}</title>
      <div>
        {owner && (
          <Link className={st.link} to="/panel/berberler">
            Berberler
          </Link>
        )}
        <h1 className={st.title}>{owner ? b.displayName : "Saatlerim"}</h1>
        {owner && !b.hasAccount && <p className={st.meta}>Bu berberin panel hesabı yok.</p>}
      </div>
      {owner && <Profile barber={b} timeZone={tz} />}
      {/* key: start from the server's copy again after every save */}
      <WeeklyHours key={JSON.stringify([b.workingHours, b.breaks])} barber={b} timeZone={tz} />
      <TimeOffs barber={b} timeZone={tz} />
    </main>
  );
}

function Profile({ barber, timeZone }: { barber: BarberDetail; timeZone: string }) {
  const queryClient = useQueryClient();
  const services = useQuery({ queryKey: ["panel", "services"], queryFn: panelApi.services });
  const [name, setName] = useState(barber.displayName);
  const [active, setActive] = useState(barber.isActive);
  const [serviceIds, setServiceIds] = useState(barber.serviceIds);
  const [notice, setNotice] = useState<string>();

  const save = useGuardedChange(
    (_: null, cancel) => settingsApi.saveBarber(barber.id, { displayName: name.trim(), isActive: active, serviceIds }, cancel),
    (result) => {
      void queryClient.invalidateQueries({ queryKey: ["panel"] });
      void queryClient.invalidateQueries({ queryKey: ["barbers"] });
      setNotice(`Kaydedildi.${cancelledNote(result)}`);
    },
    timeZone,
  );

  return (
    <section className={st.section} aria-labelledby="profile-title">
      <h2 id="profile-title">Profil</h2>
      <form
        className={st.form}
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          setNotice(undefined);
          save.submit(null);
        }}
      >
        <Field id="barber-name" label="Görünen adı" error={save.error?.field("displayName")}>
          <input value={name} onChange={(e) => setName(e.target.value)} />
        </Field>
        <fieldset className={st.form} style={{ border: 0, padding: 0, margin: 0 }}>
          <legend style={{ fontWeight: 600, marginBottom: "var(--space-1)" }}>Verdiği hizmetler</legend>
          <div className={st.checks}>
            {(services.data ?? []).map((x) => (
              <label key={x.id}>
                <input
                  type="checkbox"
                  checked={serviceIds.includes(x.id)}
                  onChange={(e) => setServiceIds(e.target.checked ? [...serviceIds, x.id] : serviceIds.filter((i) => i !== x.id))}
                />
                {x.name}
              </label>
            ))}
          </div>
        </fieldset>
        <label className={st.row}>
          <input type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} />
          Aktif (online randevu alabilir)
        </label>
        {save.error && Object.keys(save.error.errors).length === 0 && (
          <p role="alert" className={s.alert}>
            {save.error.title}
          </p>
        )}
        <div className={st.row}>
          <button type="submit" className={s.primary} disabled={save.isPending}>
            Profili kaydet
          </button>
          <span role="status" className={st.saved}>
            {notice}
          </span>
        </div>
      </form>
      {save.dialog}
    </section>
  );
}

type Span = { start: string; end: string }; // "HH:MM"
type Week = Record<Weekday, { work: Span[]; breaks: Span[] }>;

const hhmm = (t: string) => t.slice(0, 5);

function toWeek(b: BarberDetail): Week {
  const week = Object.fromEntries(DAYS.map((d) => [d.key, { work: [], breaks: [] }])) as unknown as Week;
  for (const w of b.workingHours) week[w.dayOfWeek].work.push({ start: hhmm(w.start), end: hhmm(w.end) });
  for (const w of b.breaks) week[w.dayOfWeek].breaks.push({ start: hhmm(w.start), end: hhmm(w.end) });
  for (const d of DAYS) {
    week[d.key].work.sort((x, y) => x.start.localeCompare(y.start));
    week[d.key].breaks.sort((x, y) => x.start.localeCompare(y.start));
  }
  return week;
}

function fromWeek(week: Week): { workingHours: ScheduleWindow[]; breaks: ScheduleWindow[] } {
  const flat = (kind: "work" | "breaks") =>
    DAYS.flatMap((d) => week[d.key][kind].map((x) => ({ dayOfWeek: d.key, start: `${x.start}:00`, end: `${x.end}:00` })));
  return { workingHours: flat("work"), breaks: flat("breaks") };
}

function WeeklyHours({ barber, timeZone }: { barber: BarberDetail; timeZone: string }) {
  const queryClient = useQueryClient();
  const [week, setWeek] = useState(() => toWeek(barber));
  const [notice, setNotice] = useState<string>();
  const [localError, setLocalError] = useState<string>();

  const save = useGuardedChange(
    (body: ReturnType<typeof fromWeek>, cancel) => settingsApi.saveSchedule(barber.id, body, cancel),
    (result) => {
      void queryClient.invalidateQueries({ queryKey: ["panel", "barber", barber.id] });
      void queryClient.invalidateQueries({ queryKey: ["slots"] });
      setNotice(`Çalışma saatleri kaydedildi.${cancelledNote(result)}`);
    },
    timeZone,
  );

  const update = (day: Weekday, kind: "work" | "breaks", fn: (spans: Span[]) => Span[]) => {
    setNotice(undefined);
    setWeek({ ...week, [day]: { ...week[day], [kind]: fn(week[day][kind]) } });
  };

  const submit = () => {
    const bad = DAYS.find((d) => [...week[d.key].work, ...week[d.key].breaks].some((x) => !x.start || !x.end || x.end <= x.start));
    setLocalError(bad ? `${bad.name}: her aralığın bitişi başlangıcından sonra olmalı.` : undefined);
    if (!bad) save.submit(fromWeek(week));
  };

  return (
    <section className={st.section} aria-labelledby="hours-title">
      <h2 id="hours-title">Haftalık çalışma saatleri</h2>
      <p className={st.lede}>Online randevular yalnızca bu saatlerin içine, molaların dışına verilir.</p>
      <div className={st.week}>
        {DAYS.map((d) => {
          const { work, breaks } = week[d.key];
          return (
            <div key={d.key} className={st.day} role="group" aria-label={d.name}>
              <span className={st.dayName}>{d.name}</span>
              <div className={st.windows}>
                {work.length === 0 && <span className={st.closed}>Kapalı</span>}
                {work.map((x, i) => (
                  <SpanRow
                    key={`w${i}`}
                    kind="work"
                    label={`${d.name} çalışma ${i + 1}`}
                    span={x}
                    onChange={(next) => update(d.key, "work", (all) => all.map((y, j) => (j === i ? next : y)))}
                    onRemove={() => update(d.key, "work", (all) => all.filter((_, j) => j !== i))}
                  />
                ))}
                {breaks.map((x, i) => (
                  <SpanRow
                    key={`b${i}`}
                    kind="break"
                    label={`${d.name} mola ${i + 1}`}
                    span={x}
                    onChange={(next) => update(d.key, "breaks", (all) => all.map((y, j) => (j === i ? next : y)))}
                    onRemove={() => update(d.key, "breaks", (all) => all.filter((_, j) => j !== i))}
                  />
                ))}
                <div className={st.row}>
                  <button
                    type="button"
                    className={st.textButton}
                    onClick={() => update(d.key, "work", (all) => [...all, all.length === 0 ? { start: "09:00", end: "19:00" } : { start: "", end: "" }])}
                  >
                    {work.length === 0 ? `${d.name} aç` : "Saat ekle"}
                  </button>
                  {work.length > 0 && (
                    <button
                      type="button"
                      className={st.textButton}
                      onClick={() => update(d.key, "breaks", (all) => [...all, { start: "13:00", end: "14:00" }])}
                    >
                      Mola ekle
                    </button>
                  )}
                </div>
              </div>
            </div>
          );
        })}
      </div>
      {(localError ?? save.error) && (
        <p role="alert" className={s.alert}>
          {localError ?? save.error?.field("workingHours") ?? save.error?.field("breaks") ?? save.error?.title}
        </p>
      )}
      <div className={st.row}>
        <button type="button" className={s.primary} disabled={save.isPending} onClick={submit}>
          Saatleri kaydet
        </button>
        <span role="status" className={st.saved}>
          {notice}
        </span>
      </div>
      {save.dialog}
    </section>
  );
}

function SpanRow(props: { kind: "work" | "break"; label: string; span: Span; onChange: (s: Span) => void; onRemove: () => void }) {
  const { kind, label, span, onChange, onRemove } = props;
  return (
    <div className={st.window} data-kind={kind}>
      <span className={st.windowLabel}>{kind === "work" ? "Açık" : "Mola"}</span>
      <input type="time" step={300} aria-label={`${label} başlangıç`} value={span.start} onChange={(e) => onChange({ ...span, start: e.target.value })} />
      <span aria-hidden="true">–</span>
      <input type="time" step={300} aria-label={`${label} bitiş`} value={span.end} onChange={(e) => onChange({ ...span, end: e.target.value })} />
      <button type="button" className={st.textButton} data-tone="bad" onClick={onRemove} aria-label={`${label} kaldır`}>
        Kaldır
      </button>
    </div>
  );
}

function TimeOffs({ barber, timeZone }: { barber: BarberDetail; timeZone: string }) {
  const queryClient = useQueryClient();
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [reason, setReason] = useState("");
  const [notice, setNotice] = useState<string>();
  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: ["panel", "barber", barber.id] });
    void queryClient.invalidateQueries({ queryKey: ["slots"] });
  };

  const add = useGuardedChange(
    (body: { startUtc: string; endUtc: string; reason: string | null }, cancel) => settingsApi.addTimeOff(barber.id, body, cancel),
    (result) => {
      refresh();
      setFrom("");
      setTo("");
      setReason("");
      setNotice(`İzin eklendi.${cancelledNote(result)}`);
    },
    timeZone,
  );
  const remove = useMutation({
    mutationFn: settingsApi.deleteTimeOff,
    onSuccess: () => (refresh(), setNotice("İzin kaldırıldı.")),
  });

  // datetime-local gives "2030-01-07T09:00" in the shop's wall clock.
  const toUtc = (v: string) => zonedToUtc(v.slice(0, 10), v.slice(11, 16), timeZone).toISOString();
  const upcoming = barber.timeOffs.filter((t) => new Date(t.endUtc).getTime() > Date.now());

  return (
    <section className={st.section} aria-labelledby="timeoff-title">
      <h2 id="timeoff-title">İzinler</h2>
      <p className={st.lede}>İzinli olduğun aralıkta online randevu alınmaz. Bir günlük izin için 09:00'dan 19:00'a gir.</p>
      {upcoming.length > 0 && (
        <ul className={st.list}>
          {upcoming.map((t) => (
            <li key={t.id}>
              <span className={st.grow}>
                <strong>
                  {formatWhen(t.startUtc, timeZone)} – {formatSameDayEnd(t.startUtc, t.endUtc, timeZone)}
                </strong>{" "}
                {t.reason && <span className={st.meta}>{t.reason}</span>}
              </span>
              <button type="button" className={st.textButton} data-tone="bad" disabled={remove.isPending} onClick={() => remove.mutate(t.id)}>
                Kaldır
              </button>
            </li>
          ))}
        </ul>
      )}
      <form
        className={st.form}
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          setNotice(undefined);
          if (from && to) add.submit({ startUtc: toUtc(from), endUtc: toUtc(to), reason: reason.trim() || null });
        }}
      >
        <div className={st.grid2}>
          <Field id="off-from" label="Başlangıç">
            <input type="datetime-local" value={from} onChange={(e) => setFrom(e.target.value)} className={c.select} />
          </Field>
          <Field id="off-to" label="Bitiş" error={add.error?.field("endUtc")}>
            <input type="datetime-local" value={to} min={from || undefined} onChange={(e) => setTo(e.target.value)} className={c.select} />
          </Field>
        </div>
        <Field id="off-reason" label="Açıklama (isteğe bağlı)" error={add.error?.field("reason")}>
          <input value={reason} onChange={(e) => setReason(e.target.value)} />
        </Field>
        {add.error && Object.keys(add.error.errors).length === 0 && (
          <p role="alert" className={s.alert}>
            {add.error.title}
          </p>
        )}
        <div className={st.row}>
          <button type="submit" className={s.primary} disabled={!from || !to || add.isPending}>
            İzin ekle
          </button>
          <span role="status" className={st.saved}>
            {notice}
          </span>
        </div>
      </form>
      {add.dialog}
    </section>
  );
}

/** "19:00" when the time off ends on the day it starts, else the full date. */
function formatSameDayEnd(startUtc: string, endUtc: string, tz: string) {
  const sameDay = formatWhen(startUtc, tz).split(",")[0] === formatWhen(endUtc, tz).split(",")[0];
  return sameDay ? formatTime(endUtc, tz) : formatWhen(endUtc, tz);
}
