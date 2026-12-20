import { useState } from "react";
import { Link } from "react-router";
import { useMutation, useQuery } from "@tanstack/react-query";
import { ApiError } from "../../../api/client";
import { bookingApi } from "../../../api/booking";
import { panelApi, settingsApi } from "../../../api/panel";
import { formatLongDay, localDate } from "../../../lib/time";
import s from "../../booking/booking.module.css";
import { Field } from "./Field";
import st from "./settings.module.css";

/** Owner only: who works here, and inviting a new barber. */
export function BarbersPage() {
  const barbers = useQuery({ queryKey: ["panel", "barbers"], queryFn: panelApi.barbers });

  return (
    <main className={st.page}>
      <title>Berberler</title>
      <h1 className={st.title}>Berberler</h1>
      {barbers.data && barbers.data.length === 0 && <p className={s.empty}>Henüz berber yok. Aşağıdan ilk berberini davet et.</p>}
      {barbers.data && barbers.data.length > 0 && (
        <ul className={st.list}>
          {barbers.data.map((b) => (
            <li key={b.id}>
              <span className={st.grow}>
                <strong>{b.displayName}</strong>{" "}
                {!b.isActive && (
                  <span className={st.tag} data-tone="off">
                    Pasif
                  </span>
                )}
              </span>
              <Link className={st.link} to={`/panel/berberler/${b.id}`} aria-label={`${b.displayName}: saatler ve hizmetler`}>
                Saatler ve hizmetler
              </Link>
            </li>
          ))}
        </ul>
      )}
      <Invite />
    </main>
  );
}

function Invite() {
  const [email, setEmail] = useState("");
  const [copied, setCopied] = useState(false);
  const shop = useQuery({ queryKey: ["shop"], queryFn: bookingApi.shop });
  const invite = useMutation({ mutationFn: () => settingsApi.invite(email.trim()), onSuccess: () => setEmail("") });
  const err = invite.error instanceof ApiError ? invite.error : undefined;

  return (
    <section className={st.section} aria-labelledby="invite-title">
      <h2 id="invite-title">Berber davet et</h2>
      <p className={st.lede}>
        Davet bağlantısı e-postayla gider. Berber bağlantıyı açıp adını ve şifresini seçince takviminde koltuğu belirir. Bağlantı 7 gün
        geçerlidir.
      </p>
      <form
        className={st.form}
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          setCopied(false);
          invite.mutate();
        }}
      >
        <Field id="invite-email" label="Berberin e-postası" error={err?.field("email") ?? (err?.code === "email_in_use" ? err.title : undefined)}>
          <input type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
        </Field>
        <div>
          <button type="submit" className={s.primary} disabled={invite.isPending || !email.trim()}>
            {invite.isPending ? "Gönderiliyor…" : "Davet gönder"}
          </button>
        </div>
      </form>
      {invite.data && (
        <div role="status" className={st.form}>
          <p>
            Davet gönderildi. {formatLongDay(localDate(new Date(invite.data.expiresUtc), shop.data?.timeZoneId ?? "Europe/Istanbul"))} tarihine kadar geçerli.
            E-posta ulaşmazsa bu bağlantıyı WhatsApp'tan da iletebilirsin:
          </p>
          <div className={st.copyBox}>
            <code>{invite.data.inviteUrl}</code>
            <button
              type="button"
              className={st.textButton}
              onClick={() => void navigator.clipboard?.writeText(invite.data.inviteUrl).then(() => setCopied(true))}
            >
              {copied ? "Kopyalandı" : "Kopyala"}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
