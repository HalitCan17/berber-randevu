import type { Ref } from "react";
import s from "./booking.module.css";

export interface Details {
  name: string;
  phone: string;
  email: string;
  consent: boolean;
}

export type FieldErrors = Partial<Record<"name" | "phone" | "email" | "kvkkConsent", string>> & Record<string, string | undefined>;

export const emptyDetails: Details = { name: "", phone: "", email: "", consent: false };

/** Quick checks before sending; the server checks again and has the final word. */
export function validateDetails(d: Details): FieldErrors {
  const errors: FieldErrors = {};
  if (d.name.trim().length < 2) errors.name = "Adını yaz, berber seni böyle karşılayacak.";
  if (d.phone.replace(/\D/g, "").length < 10) errors.phone = "Telefon numaranı yaz, örneğin 0532 123 45 67.";
  if (!/^\S+@\S+\.\S+$/.test(d.email.trim())) errors.email = "Onay e-postası için geçerli bir adres yaz.";
  if (!d.consent) errors.kvkkConsent = "Randevu alabilmek için onay vermen gerekiyor.";
  return errors;
}

export function DetailsForm(props: {
  ref?: Ref<HTMLElement>;
  id: string;
  value: Details;
  errors: FieldErrors;
  message?: string;
  onChange: (next: Details) => void;
  onSubmit: () => void;
}) {
  const { ref, id, value, errors, message, onChange, onSubmit } = props;
  const set = <K extends keyof Details>(key: K, v: Details[K]) => onChange({ ...value, [key]: v });

  return (
    <section ref={ref} className={s.step} aria-labelledby="details-title">
      <h2 id="details-title">Seni nasıl tanıyalım?</h2>
      <p className={s.muted}>Onay ve hatırlatmaları bu bilgilere göndereceğiz.</p>
      <form
        id={id}
        className={s.form}
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          onSubmit();
        }}
      >
        <Field id="name" label="Adın soyadın" error={errors.name}>
          <input
            id="name"
            autoComplete="name"
            value={value.name}
            onChange={(e) => set("name", e.target.value)}
            aria-invalid={!!errors.name || undefined}
            aria-describedby={errors.name ? "name-error" : undefined}
          />
        </Field>
        <Field id="phone" label="Telefon" error={errors.phone}>
          <input
            id="phone"
            type="tel"
            inputMode="tel"
            autoComplete="tel"
            placeholder="0532 123 45 67"
            value={value.phone}
            onChange={(e) => set("phone", e.target.value)}
            aria-invalid={!!errors.phone || undefined}
            aria-describedby={errors.phone ? "phone-error" : undefined}
          />
        </Field>
        <Field id="email" label="E-posta" error={errors.email}>
          <input
            id="email"
            type="email"
            inputMode="email"
            autoComplete="email"
            value={value.email}
            onChange={(e) => set("email", e.target.value)}
            aria-invalid={!!errors.email || undefined}
            aria-describedby={errors.email ? "email-error" : undefined}
          />
        </Field>

        <div className={s.consent}>
          <label className={s.consentLabel}>
            <input
              type="checkbox"
              checked={value.consent}
              onChange={(e) => set("consent", e.target.checked)}
              aria-invalid={!!errors.kvkkConsent || undefined}
              aria-describedby={errors.kvkkConsent ? "consent-error" : undefined}
            />
            <span>Randevu için kişisel verilerimin işlenmesini kabul ediyorum.</span>
          </label>
          <details className={s.notice}>
            <summary>Aydınlatma metnini oku</summary>
            <p>
              Adın, telefonun ve e-postan yalnızca randevunu oluşturmak, onay ve hatırlatma göndermek için kullanılır.
              Üçüncü kişilerle paylaşılmaz. Randevudan 12 ay sonra kendiliğinden silinir; daha önce silinmesini istersen
              dükkânı araman yeterli.
            </p>
          </details>
          {errors.kvkkConsent && (
            <p id="consent-error" className={s.fieldError}>
              {errors.kvkkConsent}
            </p>
          )}
        </div>

        {message && (
          <p role="alert" className={s.alert}>
            {message}
          </p>
        )}
      </form>
    </section>
  );
}

function Field(props: { id: string; label: string; error?: string; children: React.ReactNode }) {
  return (
    <div className={s.field}>
      <label htmlFor={props.id}>{props.label}</label>
      {props.children}
      {props.error && (
        <p id={`${props.id}-error`} className={s.fieldError}>
          {props.error}
        </p>
      )}
    </div>
  );
}
