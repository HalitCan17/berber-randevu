import type { Shop } from "../../api/booking";
import s from "./booking.module.css";

/** The shop's name set like the painted sign over the door. */
export function ShopSign({ shop }: { shop: Shop }) {
  return (
    <header className={s.sign}>
      <h1 className={s.signName}>{shop.name}</h1>
      {(shop.address || shop.phone) && (
        <p className={s.signMeta}>
          {shop.address && <span>{shop.address}</span>}
          {shop.phone && <a href={`tel:${shop.phone.replace(/[^\d+]/g, "")}`}>{shop.phone}</a>}
        </p>
      )}
    </header>
  );
}
