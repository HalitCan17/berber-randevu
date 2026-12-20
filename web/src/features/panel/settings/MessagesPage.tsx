import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { bookingApi } from "../../../api/booking";
import { settingsApi, type MessageStatus } from "../../../api/panel";
import { formatWhen } from "../../../lib/time";
import s from "../../booking/booking.module.css";
import st from "./settings.module.css";

const FILTERS: { key?: MessageStatus; label: string }[] = [
  { label: "Tümü" },
  { key: "Pending", label: "Bekleyen" },
  { key: "Sent", label: "Gönderilen" },
  { key: "Failed", label: "Gönderilemeyen" },
];

const statusText: Record<MessageStatus, { label: string; tone?: string }> = {
  Pending: { label: "Bekliyor", tone: "off" },
  Sent: { label: "Gönderildi" },
  Failed: { label: "Gönderilemedi", tone: "bad" },
};

const kindText: Record<string, string> = {
  Confirmation: "Onay",
  Rescheduled: "Saat değişikliği",
  CancelledByCustomer: "Müşteri iptali",
  CancelledByShop: "Dükkân iptali",
  Reminder24h: "Hatırlatma (1 gün önce)",
  Reminder2h: "Hatırlatma (2 saat önce)",
  BarberInvite: "Berber daveti",
};

/** Owner only: every email and SMS the system queued, so "I never got a message" can be checked. */
export function MessagesPage() {
  const shop = useQuery({ queryKey: ["shop"], queryFn: bookingApi.shop });
  const tz = shop.data?.timeZoneId ?? "Europe/Istanbul";
  const [status, setStatus] = useState<MessageStatus>();
  const messages = useQuery({
    queryKey: ["panel", "messages", status ?? "all"],
    queryFn: () => settingsApi.messages(status),
    refetchInterval: 30_000,
  });

  return (
    <main className={st.page}>
      <title>Mesajlar</title>
      <h1 className={st.title}>Mesajlar</h1>
      <p className={st.lede}>
        Müşterilere ve berberlere giden e-posta ve SMS'ler. Gönderilemeyen bir mesaj birkaç kez yeniden denenir; en yeni 200 mesaj
        listelenir.
      </p>
      <div className={st.chips} role="radiogroup" aria-label="Duruma göre">
        {FILTERS.map((f) => (
          <label key={f.label} className={st.chip}>
            <input type="radio" name="status" className="visually-hidden" checked={status === f.key} onChange={() => setStatus(f.key)} />
            {f.label}
          </label>
        ))}
      </div>
      {messages.isError && (
        <p role="alert" className={s.alert}>
          Mesajlar yüklenemedi.
        </p>
      )}
      {messages.data && messages.data.length === 0 && <p className={s.empty}>Bu durumda mesaj yok.</p>}
      {messages.data && messages.data.length > 0 && (
        <ul className={st.list}>
          {messages.data.map((m) => (
            <li key={m.id}>
              <details className={`${st.message} ${st.grow}`}>
                <summary>
                  <strong>{kindText[m.kind] ?? m.kind}</strong>{" "}
                  <span className={st.meta}>
                    {m.channel === "sms" ? "SMS" : "E-posta"}, {m.to}, {formatWhen(m.sentUtc ?? m.dueUtc, tz)}
                  </span>{" "}
                  <span className={st.tag} data-tone={statusText[m.status].tone}>
                    {statusText[m.status].label}
                  </span>
                </summary>
                {m.subject && <p className={st.meta}>Konu: {m.subject}</p>}
                <pre>{m.body}</pre>
                {m.lastError && (
                  <p className={st.meta}>
                    Son hata ({m.attempts}. deneme): {m.lastError}
                  </p>
                )}
              </details>
            </li>
          ))}
        </ul>
      )}
    </main>
  );
}
