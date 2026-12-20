import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { bookingApi } from "../../../api/booking";
import { settingsApi } from "../../../api/panel";
import { addDays, formatPrice, localDate, zonedToUtc } from "../../../lib/time";
import s from "../../booking/booking.module.css";
import { useMe } from "../PanelLayout";
import st from "./settings.module.css";

type Range = "thisMonth" | "lastMonth" | "last30" | "thisYear";

const RANGES: { key: Range; label: string }[] = [
  { key: "thisMonth", label: "Bu ay" },
  { key: "lastMonth", label: "Geçen ay" },
  { key: "last30", label: "Son 30 gün" },
  { key: "thisYear", label: "Bu yıl" },
];

/** [first day, day after the last] as shop-local dates. */
export function rangeDates(range: Range, today: string): [string, string] {
  const [y, m] = today.split("-").map(Number) as [number, number];
  const first = (yy: number, mm: number) => `${yy}-${String(mm).padStart(2, "0")}-01`;
  switch (range) {
    case "thisMonth":
      return [first(y, m), m === 12 ? first(y + 1, 1) : first(y, m + 1)];
    case "lastMonth":
      return [m === 1 ? first(y - 1, 12) : first(y, m - 1), first(y, m)];
    case "last30":
      return [addDays(today, -29), addDays(today, 1)];
    case "thisYear":
      return [`${y}-01-01`, `${y + 1}-01-01`];
  }
}

const percent = (x: number) => `%${Math.round(x * 100)}`;

export function StatsPage() {
  const me = useMe();
  const shop = useQuery({ queryKey: ["shop"], queryFn: bookingApi.shop });
  const tz = shop.data?.timeZoneId ?? "Europe/Istanbul";
  const [range, setRange] = useState<Range>("thisMonth");
  const [fromDate, toDate] = rangeDates(range, localDate(new Date(), tz));
  const from = zonedToUtc(fromDate, "00:00", tz).toISOString();
  const to = zonedToUtc(toDate, "00:00", tz).toISOString();

  const stats = useQuery({
    queryKey: ["panel", "stats", from, to],
    queryFn: () => settingsApi.stats(from, to),
    enabled: !!shop.data,
  });
  const d = stats.data;

  return (
    <main className={st.page}>
      <title>İstatistik</title>
      <h1 className={st.title}>{me.role === "Owner" ? "İstatistik" : "İstatistiklerim"}</h1>
      <div className={st.chips} role="radiogroup" aria-label="Dönem">
        {RANGES.map((r) => (
          <label key={r.key} className={st.chip}>
            <input type="radio" name="range" className="visually-hidden" checked={range === r.key} onChange={() => setRange(r.key)} />
            {r.label}
          </label>
        ))}
      </div>

      {stats.isError && (
        <p role="alert" className={s.alert}>
          İstatistikler yüklenemedi. Sayfayı yenileyip tekrar dene.
        </p>
      )}
      {d && d.total === 0 && <p className={s.empty}>Bu dönemde randevu yok.</p>}
      {d && d.total > 0 && (
        <>
          <dl className={st.figures}>
            <div>
              <dt>Randevu</dt>
              <dd>{d.total}</dd>
            </div>
            <div>
              <dt>Gelen</dt>
              <dd>{d.completed}</dd>
            </div>
            <div>
              <dt>Gelmeyen oranı</dt>
              <dd>{d.completed + d.noShow === 0 ? "–" : percent(d.noShowRate)}</dd>
            </div>
            <div>
              <dt>Ciro</dt>
              <dd>{formatPrice(d.revenueTry)}</dd>
            </div>
          </dl>
          <p className={st.meta}>
            {d.upcoming > 0 && `${d.upcoming} randevu henüz gelmedi. `}
            {d.cancelledByCustomer + d.cancelledByShop > 0 &&
              `${d.cancelledByCustomer} müşteri iptali, ${d.cancelledByShop} dükkân iptali. `}
            Ciro, gelen müşterilerin hizmetlerinin bugünkü fiyatıyla hesaplanır.
          </p>

          {d.topServices.length > 0 && (
            <section className={st.section} aria-labelledby="top-title">
              <h2 id="top-title">En çok alınan hizmetler</h2>
              <table className={st.table}>
                <thead>
                  <tr>
                    <th>Hizmet</th>
                    <th className={st.num}>Randevu</th>
                  </tr>
                </thead>
                <tbody>
                  {d.topServices.map((x) => (
                    <tr key={x.serviceId}>
                      <td>{x.name}</td>
                      <td className={st.num}>{x.count}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </section>
          )}

          {me.role === "Owner" && d.perBarber.length > 0 && (
            <section className={st.section} aria-labelledby="barbers-title">
              <h2 id="barbers-title">Berberlere göre</h2>
              <table className={st.table}>
                <thead>
                  <tr>
                    <th>Berber</th>
                    <th className={st.num}>Randevu</th>
                    <th className={st.num}>Gelen</th>
                    <th className={st.num}>Gelmeyen</th>
                  </tr>
                </thead>
                <tbody>
                  {d.perBarber.map((x) => (
                    <tr key={x.barberId}>
                      <td>{x.name}</td>
                      <td className={st.num}>{x.total}</td>
                      <td className={st.num}>{x.completed}</td>
                      <td className={st.num}>{x.noShow}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </section>
          )}
        </>
      )}
    </main>
  );
}
