import { useState } from "react";
import { useNavigate, useSearchParams } from "react-router";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ApiError, resetCsrf } from "../../api/client";
import { authApi } from "../../api/panel";
import s from "../booking/booking.module.css";
import p from "./panel.module.css";

/** Only same-site paths inside the panel; anything else could send people to another site. */
export function safeNext(next: string | null): string {
  return next && next.startsWith("/panel") && !next.startsWith("//") ? next : "/panel";
}

export function LoginPage() {
  const navigate = useNavigate();
  const [params] = useSearchParams();
  const queryClient = useQueryClient();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");

  const login = useMutation({
    mutationFn: () => authApi.login(email.trim(), password),
    onSuccess: (me) => {
      resetCsrf(); // the anti-forgery token is tied to the signed-in user
      queryClient.setQueryData(["me"], me);
      void navigate(safeNext(params.get("next")), { replace: true });
    },
  });

  const error = login.error instanceof ApiError ? login.error.title : login.error ? "Giriş yapılamadı. Tekrar dene." : undefined;

  return (
    <main className={p.centered}>
      <title>Panel girişi</title>
      <h1 className={p.entryTitle}>Panel girişi</h1>
      <p className={s.muted}>Dükkân sahibi ve berberler içindir. Randevu almak için ana sayfayı kullan.</p>
      <form
        className={s.form}
        onSubmit={(e) => {
          e.preventDefault();
          login.mutate();
        }}
      >
        <div className={s.field}>
          <label htmlFor="email">E-posta</label>
          <input id="email" type="email" autoComplete="username" required value={email} onChange={(e) => setEmail(e.target.value)} />
        </div>
        <div className={s.field}>
          <label htmlFor="password">Şifre</label>
          <input
            id="password"
            type="password"
            autoComplete="current-password"
            required
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
        </div>
        {error && (
          <p role="alert" className={s.alert}>
            {error}
          </p>
        )}
        <button type="submit" className={s.primary} disabled={login.isPending}>
          {login.isPending ? "Giriş yapılıyor…" : "Giriş yap"}
        </button>
      </form>
    </main>
  );
}
