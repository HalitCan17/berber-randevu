import { useState } from "react";
import { useMutation } from "@tanstack/react-query";
import { ApiError } from "../../api/client";
import type { AppointmentStatus } from "../../api/manage";
import { panelApi, type PanelAppointment } from "../../api/panel";
import { formatLongDay, formatTime, localDate } from "../../lib/time";
import s from "../booking/booking.module.css";
import { Sheet } from "./Sheet";
import c from "./calendar.module.css";

export const statusLabel: Record<AppointmentStatus, string> = {
  Booked: "Bekleniyor",
  Completed: "Geldi",
  NoShow: "Gelmedi",
  CancelledByCustomer: "Müşteri iptal etti",
  CancelledByShop: "Dükkân iptal etti",
};

const doneMessage: Partial<Record<AppointmentStatus, string>> = {
  Completed: "geldi olarak işaretlendi",
  NoShow: "gelmedi olarak işaretlendi",
  CancelledByShop: "randevusu iptal edildi",
};

/** Details of one booking and what the staff can do with it right now. */
export function AppointmentSheet(props: {
  appointment: PanelAppointment;
  timeZone: string;
  onClose: () => void;
  onChanged: (message: string) => void;
}) {
  const { appointment: a, timeZone, onClose, onChanged } = props;
  const [confirmCancel, setConfirmCancel] = useState(false);
  const started = new Date(a.startUtc).getTime() <= Date.now();

  const change = useMutation({
    mutationFn: (status: AppointmentStatus) => panelApi.setStatus(a.id, status),
    onSuccess: (next) => onChanged(`${next.customerName} ${doneMessage[next.status] ?? "güncellendi"}.`),
  });
  const error = change.error instanceof ApiError ? change.error.title : change.error ? "Durum değiştirilemedi. Tekrar dene." : undefined;

  const actions: { status: AppointmentStatus; label: string }[] = [];
  if ((a.status === "Booked" && started) || a.status === "NoShow") actions.push({ status: "Completed", label: a.status === "NoShow" ? "Geldi olarak düzelt" : "Geldi" });
  if ((a.status === "Booked" && started) || a.status === "Completed") actions.push({ status: "NoShow", label: a.status === "Completed" ? "Gelmedi olarak düzelt" : "Gelmedi" });
  const canCancel = a.status === "Booked";

  return (
    <Sheet title={a.customerName} onClose={onClose}>
      <dl className={c.facts}>
        <dt>Saat</dt>
        <dd>
          {formatLongDay(localDate(new Date(a.startUtc), timeZone))}, {formatTime(a.startUtc, timeZone)}–{formatTime(a.endUtc, timeZone)}
        </dd>
        <dt>Hizmet</dt>
        <dd>{a.serviceName}</dd>
        <dt>Berber</dt>
        <dd>
          {a.barberName}
          {a.wasAnyBarber && <span className={c.hint}> (müşteri “Fark etmez” seçti)</span>}
        </dd>
        <dt>Telefon</dt>
        <dd>
          <a href={`tel:${a.customerPhone}`}>{a.customerPhone}</a>
        </dd>
        {a.customerEmail && (
          <>
            <dt>E-posta</dt>
            <dd>{a.customerEmail}</dd>
          </>
        )}
        <dt>Durum</dt>
        <dd data-status={a.status} className={c.statusText}>
          {statusLabel[a.status]}
        </dd>
      </dl>

      {error && (
        <p role="alert" className={s.alert}>
          {error}
        </p>
      )}

      {a.status === "Booked" && !started && (
        <p className={c.hint}>“Geldi” ve “Gelmedi” randevu saati gelince açılır.</p>
      )}

      {!confirmCancel && (actions.length > 0 || canCancel) && (
        <div className={c.sheetActions}>
          {actions.map((x) => (
            <button key={x.status} type="button" className={s.primary} disabled={change.isPending} onClick={() => change.mutate(x.status)}>
              {x.label}
            </button>
          ))}
          {canCancel && (
            <button type="button" className={c.dangerQuiet} onClick={() => setConfirmCancel(true)}>
              Randevuyu iptal et
            </button>
          )}
        </div>
      )}

      {confirmCancel && (
        <div className={c.confirm}>
          <p>
            {started
              ? "Randevu iptal edilecek."
              : "Randevu iptal edilecek ve müşteriye iptal mesajı gönderilecek."}{" "}
            Emin misin?
          </p>
          <div className={c.sheetActions}>
            <button type="button" className={c.danger} disabled={change.isPending} onClick={() => change.mutate("CancelledByShop")}>
              {change.isPending ? "İptal ediliyor…" : "Evet, iptal et"}
            </button>
            <button type="button" className={c.quiet} onClick={() => setConfirmCancel(false)}>
              Vazgeç
            </button>
          </div>
        </div>
      )}
    </Sheet>
  );
}
