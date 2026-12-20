import type { Barber } from "../../api/booking";
import s from "./booking.module.css";

/** "Any barber": the shop gives the time to whoever is free and least busy that day. */
export const ANY = "any";

export function BarberPicker(props: { barbers?: Barber[]; value: string; onChange: (id: string) => void }) {
  const { barbers, value, onChange } = props;
  const options = [{ id: ANY, displayName: "Fark etmez" }, ...(barbers ?? [])];
  return (
    <fieldset className={s.step}>
      <legend>
        <h2>Kim kessin?</h2>
      </legend>
      <div className={s.chips}>
        {options.map((barber) => (
          <label key={barber.id} className={s.chip} data-selected={barber.id === value || undefined}>
            <input
              type="radio"
              name="barber"
              className="visually-hidden"
              checked={barber.id === value}
              onChange={() => onChange(barber.id)}
            />
            {barber.displayName}
          </label>
        ))}
      </div>
    </fieldset>
  );
}
