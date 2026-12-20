import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ApiError } from "../../../api/client";
import type { ChangeResult, PanelAppointment } from "../../../api/panel";
import { formatLongDay, formatTime, localDate } from "../../../lib/time";
import { Sheet } from "../Sheet";
import c from "../calendar.module.css";

/**
 * Schedule changes (hours, time off, holidays, a barber's services) can leave bookings without a
 * chair. The server refuses with 409 "conflicts" and lists them; we show the list and, if the owner
 * agrees, send the same change again with cancelConflicts=true. Those customers are notified.
 */
export function useGuardedChange<T>(
  run: (args: T, cancelConflicts: boolean) => Promise<ChangeResult>,
  onDone: (result: ChangeResult, args: T) => void,
  timeZone: string,
) {
  const queryClient = useQueryClient();
  const [pending, setPending] = useState<{ args: T; conflicts: PanelAppointment[] }>();

  const mutation = useMutation({
    mutationFn: (v: { args: T; cancel: boolean }) => run(v.args, v.cancel),
    onSuccess: (result, v) => {
      setPending(undefined);
      if (result.cancelledAppointmentIds.length > 0) {
        void queryClient.invalidateQueries({ queryKey: ["panel", "appointments"] });
      }
      onDone(result, v.args);
    },
    onError: (e, v) => {
      if (e instanceof ApiError && e.code === "conflicts") {
        setPending({ args: v.args, conflicts: (e.extra.conflicts as PanelAppointment[] | undefined) ?? [] });
      }
    },
  });

  const error = mutation.error instanceof ApiError ? (mutation.error.code === "conflicts" ? undefined : mutation.error) : undefined;

  const dialog = pending && (
    <Sheet title="Bu değişiklik randevularla çakışıyor" onClose={() => setPending(undefined)}>
      <p>
        Uygularsan aşağıdaki {pending.conflicts.length} randevu iptal edilecek ve müşterilere iptal mesajı gidecek.
      </p>
      <ul className={c.conflictList}>
        {pending.conflicts.map((a) => (
          <li key={a.id}>
            <strong>
              {formatLongDay(localDate(new Date(a.startUtc), timeZone))} {formatTime(a.startUtc, timeZone)}
            </strong>
            <span>
              {a.customerName}, {a.serviceName}, {a.barberName}
            </span>
          </li>
        ))}
      </ul>
      <div className={c.sheetActions}>
        <button
          type="button"
          className={c.danger}
          disabled={mutation.isPending}
          onClick={() => mutation.mutate({ args: pending.args, cancel: true })}
        >
          {mutation.isPending ? "Uygulanıyor…" : `${pending.conflicts.length} randevuyu iptal et ve uygula`}
        </button>
        <button type="button" className={c.quiet} onClick={() => setPending(undefined)}>
          Vazgeç
        </button>
      </div>
    </Sheet>
  );

  return {
    submit: (args: T) => mutation.mutate({ args, cancel: false }),
    isPending: mutation.isPending,
    /** A non-conflict failure (validation, network) to show next to the form. */
    error,
    unexpected: mutation.error && !(mutation.error instanceof ApiError),
    dialog,
  };
}

/** "2 randevu iptal edildi" tail for a success message, or nothing. */
export const cancelledNote = (r: ChangeResult) =>
  r.cancelledAppointmentIds.length > 0 ? ` ${r.cancelledAppointmentIds.length} randevu iptal edildi, müşterilere haber verilecek.` : "";
