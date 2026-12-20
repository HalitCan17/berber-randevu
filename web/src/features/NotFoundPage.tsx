import { Link } from "react-router";
import s from "./booking/booking.module.css";

export function NotFoundPage() {
  return (
    <main className={s.page}>
      <h1 className={s.signName}>Burada bir şey yok</h1>
      <p style={{ margin: "var(--space-4) 0" }}>Bu adreste bir sayfa bulunamadı. Bağlantı eksik kopyalanmış olabilir.</p>
      <Link className={s.primaryLink} to="/">
        Randevu al
      </Link>
    </main>
  );
}
