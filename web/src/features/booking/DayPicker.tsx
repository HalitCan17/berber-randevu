import { formatDayOfMonth, formatMonth, formatWeekdayShort } from "../../lib/time";
import s from "./booking.module.css";

export function DayPicker(props: { dates: string[]; value: string; onChange: (date: string) => void }) {
  const { dates, value, onChange } = props;
  return (
    <div className={s.days} role="radiogroup" aria-label="Gün">
      {dates.map((date, i) => {
        const showMonth = i === 0 || formatMonth(date) !== formatMonth(dates[i - 1]!);
        return (
          <label key={date} className={s.day} data-selected={date === value || undefined}>
            <input
              type="radio"
              name="day"
              className="visually-hidden"
              checked={date === value}
              onChange={() => onChange(date)}
            />
            {/* the spaces keep screen readers from reading "Sal8Ocak" */}
            <span className={s.dayWeekday}>{formatWeekdayShort(date)}</span>{" "}
            <span className={s.dayNumber}>{formatDayOfMonth(date)}</span>{" "}
            <span className={showMonth ? s.dayMonth : "visually-hidden"}>{formatMonth(date)}</span>
          </label>
        );
      })}
    </div>
  );
}
