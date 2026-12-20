import { Link } from "react-router";
import type { BookingConfirmation, Shop } from "../../api/booking";
import { formatLongDay, formatTime, localDate } from "../../lib/time";
import s from "./booking.module.css";

export function Confirmation({ booking, shop }: { booking: BookingConfirmation; shop: Shop }) {
  const tz = shop.timeZoneId;
  return (
    <main className={s.flow}>
      <section className={s.done} aria-labelledby="done-title">
        <h2 id="done-title">Randevun alındı</h2>
        <div className={s.ticket}>
          <p className={s.ticketDay}>{formatLongDay(localDate(new Date(booking.startUtc), tz))}</p>
          <p className={s.ticketTime}>{formatTime(booking.startUtc, tz)}</p>
          <p>
            {booking.serviceName}, {booking.barberName}
          </p>
        </div>
        <p>
          Onayı e-posta ve SMS ile de gönderdik. İptal etmen ya da saati değiştirmen gerekirse randevudan{" "}
          {shop.cancellationCutoffHours} saat öncesine kadar aşağıdaki bağlantıyı kullanabilirsin.
        </p>
        <Link className={s.primaryLink} to={`/randevu/${booking.manageToken}`}>
          Randevunu yönet
        </Link>
      </section>
    </main>
  );
}
