import { cloneElement, type ReactElement } from "react";
import s from "../../booking/booking.module.css";

/** Label, control, then either the error or a hint, wired up with aria-describedby. */
export function Field(props: { id: string; label: string; error?: string; hint?: string; children: ReactElement<Record<string, unknown>> }) {
  const { id, label, error, hint, children } = props;
  const describedBy = error ? `${id}-error` : hint ? `${id}-hint` : undefined;
  return (
    <div className={s.field}>
      <label htmlFor={id}>{label}</label>
      {cloneElement(children, { id, "aria-invalid": error ? true : undefined, "aria-describedby": describedBy })}
      {error ? (
        <p id={`${id}-error`} className={s.fieldError}>
          {error}
        </p>
      ) : (
        hint && (
          <p id={`${id}-hint`} className={s.muted}>
            {hint}
          </p>
        )
      )}
    </div>
  );
}
