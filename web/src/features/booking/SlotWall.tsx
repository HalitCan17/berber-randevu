import { useMemo } from "react";
import type { Slot } from "../../api/booking";
import { formatTime } from "../../lib/time";
import { buildWall } from "./wall";
import s from "./booking.module.css";

/**
 * The day as a tiled wall: one row per hour, one tile per quarter. Free tiles carry their time,
 * taken ones stay blank, the chosen one turns cologne yellow.
 */
export function SlotWall(props: {
  slots?: Slot[];
  loading: boolean;
  failed: boolean;
  timeZone: string;
  value?: string;
  message?: string;
  dayLabel: string;
  anyBarber: boolean;
  /** When moving an existing booking: its present start, shown on the wall but not offered. */
  current?: string;
  onChange: (startUtc: string) => void;
}) {
  const { slots, loading, failed, timeZone, value, message, dayLabel, anyBarber, current, onChange } = props;
  const currentMs = current ? new Date(current).getTime() : undefined;
  const wall = useMemo(() => buildWall(slots ?? []), [slots]);

  // Start the first row at the top of its hour, so every column is the same quarter (:00 :15 :30 :45).
  const lead = wall[0] ? Number(formatTime(wall[0].startUtc, timeZone).slice(3)) / 15 : 0;
  const trail = (4 - ((lead + wall.length) % 4)) % 4; // complete the last row so no grout shows through
  const freeCount = wall.filter((t) => t.free && new Date(t.startUtc).getTime() !== currentMs).length;

  return (
    <div className={s.wallArea}>
      {message && (
        <p role="alert" className={s.alert}>
          {message}
        </p>
      )}
      {failed ? (
        <p role="alert" className={s.alert}>
          Saatler yüklenemedi. Başka bir gün seçip geri dönmeyi dene.
        </p>
      ) : loading && !slots ? (
        <div className={s.wall} aria-busy="true" aria-label="Saatler yükleniyor">
          {Array.from({ length: 12 }, (_, i) => (
            <span key={i} className={s.tile} data-loading />
          ))}
        </div>
      ) : wall.length === 0 ? (
        <p className={s.empty}>
          Bu gün boş saat kalmadı. Başka bir gün seç{anyBarber ? "." : " ya da “Fark etmez”i dene."}
        </p>
      ) : (
        <>
          <p className={s.muted}>
            {dayLabel}: {freeCount} boş saat
          </p>
          <div className={s.wall} role="radiogroup" aria-label={`Saat, ${dayLabel}`}>
            {Array.from({ length: lead }, (_, i) => (
              <span key={`lead-${i}`} className={s.tileGap} aria-hidden="true" />
            ))}
            {wall.map((tile) => {
              const time = formatTime(tile.startUtc, timeZone);
              if (!tile.free) {
                return <span key={tile.startUtc} className={s.tile} data-taken title={`${time} dolu`} aria-hidden="true" />;
              }
              if (new Date(tile.startUtc).getTime() === currentMs) {
                return (
                  <span key={tile.startUtc} className={s.tile} data-current>
                    <span>{time}</span>
                    <span className={s.tileNote}>şu anki</span>
                  </span>
                );
              }
              const selected = tile.startUtc === value;
              return (
                <label key={tile.startUtc} className={s.tile} data-selected={selected || undefined}>
                  <input
                    type="radio"
                    name="slot"
                    className="visually-hidden"
                    aria-label={time}
                    checked={selected}
                    onChange={() => onChange(tile.startUtc)}
                  />
                  <span aria-hidden="true">{time}</span>
                </label>
              );
            })}
            {Array.from({ length: trail }, (_, i) => (
              <span key={`trail-${i}`} className={s.tileGap} aria-hidden="true" />
            ))}
          </div>
        </>
      )}
    </div>
  );
}
