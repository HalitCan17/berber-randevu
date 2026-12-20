import { useState } from "react";
import { Link, useNavigate, useParams } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ApiError, resetCsrf } from "../../api/client";
import { authApi } from "../../api/panel";
import s from "../booking/booking.module.css";
import p from "./panel.module.css";

/** Where a barber lands from the invite link the owner sent: pick a name and a password. */
export function InvitePage() {
  const { token = "" } = useParams();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const invite = useQuery({ queryKey: ["invite", token], queryFn: () => authApi.invite(token), retry: false });
  const [displayName, setDisplayName] = useState("");
  const [password, setPassword] = useState("");

  const accept = useMutation({
    mutationFn: () => authApi.acceptInvite(token, displayName.trim(), password),
    onSuccess: (me) => {
      resetCsrf();
      queryClient.setQueryData(["me"], me);
      void navigate("/panel", { replace: true });
    },
  });

  const err = accept.error instanceof ApiError ? accept.error : undefined;
  const nameError = err?.field("displayName");
  const passwordError = err?.field("password");
  const general = err && !nameError && !passwordError ? err.title : accept.error && !err ? "Hesap oluşturulamadı. Tekrar dene." : undefined;

  if (invite.isError) {
    return (
      <main className={p.centered}>
        <h1 className={p.entryTitle}>Davet geçersiz</h1>
        <p>Bu davet bağlantısının süresi dolmuş ya da daha önce kullanılmış. Dükkân sahibinden yeni bir davet iste.</p>
        <Link className={s.primaryLink} to="/panel/giris">
          Giriş sayfasına git
        </Link>
      </main>
    );
  }

  return (
    <main className={p.centered}>
      <title>Davet</title>
      <h1 className={p.entryTitle}>Panele katıl</h1>
      {invite.data ? (
        <p className={s.muted}>
          Hesabın <strong>{invite.data.email}</strong> adresiyle açılacak. Bu adresle giriş yapacaksın.
        </p>
      ) : (
        <p className={s.muted} aria-busy="true">
          Davet kontrol ediliyor…
        </p>
      )}
      <form
        className={s.form}
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          accept.mutate();
        }}
      >
        <div className={s.field}>
          <label htmlFor="displayName">Görünen adın</label>
          <input
            id="displayName"
            autoComplete="nickname"
            value={displayName}
            onChange={(e) => setDisplayName(e.target.value)}
            aria-invalid={!!nameError || undefined}
            aria-describedby={nameError ? "displayName-error" : "displayName-hint"}
          />
          {nameError ? (
            <p id="displayName-error" className={s.fieldError}>
              {nameError}
            </p>
          ) : (
            <p id="displayName-hint" className={s.muted}>
              Müşteriler randevu alırken seni bu adla görecek, örneğin “Ali Usta”.
            </p>
          )}
        </div>
        <div className={s.field}>
          <label htmlFor="password">Şifre</label>
          <input
            id="password"
            type="password"
            autoComplete="new-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            aria-invalid={!!passwordError || undefined}
            aria-describedby={passwordError ? "password-error" : "password-hint"}
          />
          {passwordError ? (
            <p id="password-error" className={s.fieldError}>
              {passwordError}
            </p>
          ) : (
            <p id="password-hint" className={s.muted}>
              En az 8 karakter, içinde bir rakam ve bir küçük harf olsun.
            </p>
          )}
        </div>
        {general && (
          <p role="alert" className={s.alert}>
            {general}
          </p>
        )}
        <button type="submit" className={s.primary} disabled={!invite.data || accept.isPending}>
          {accept.isPending ? "Hesap oluşturuluyor…" : "Hesabımı oluştur"}
        </button>
      </form>
    </main>
  );
}
