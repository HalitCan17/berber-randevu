import type { Service } from "../../api/booking";
import { formatDuration, formatPrice } from "../../lib/time";
import s from "./booking.module.css";

// The database sorts by character code (Sakal before Saç); people expect Turkish alphabetical order.
const turkish = new Intl.Collator("tr");

export function ServicePicker(props: { services?: Service[]; value?: string; onChange: (id: string) => void }) {
  const { services, value, onChange } = props;
  return (
    <fieldset className={s.step}>
      <legend>
        <h2>Ne yaptıracaksın?</h2>
      </legend>
      {!services ? (
        <p className={s.muted}>Hizmetler yükleniyor…</p>
      ) : services.length === 0 ? (
        <p className={s.muted}>Şu an online randevuya açık bir hizmet yok. Dükkânı arayarak randevu alabilirsin.</p>
      ) : (
        <ul className={s.menu}>
          {[...services].sort((a, b) => turkish.compare(a.name, b.name)).map((service) => (
            <li key={service.id}>
              <label className={s.menuRow} data-selected={service.id === value || undefined}>
                <input
                  type="radio"
                  name="service"
                  className="visually-hidden"
                  checked={service.id === value}
                  onChange={() => onChange(service.id)}
                />
                <span className={s.menuName}>{service.name}</span>
                <span className={s.menuDuration}>{formatDuration(service.durationMinutes)}</span>
                <span className={s.menuPrice}>{formatPrice(service.priceTry)}</span>
              </label>
            </li>
          ))}
        </ul>
      )}
    </fieldset>
  );
}
