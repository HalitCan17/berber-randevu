import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ApiError } from "../../../api/client";
import { settingsApi, type ShopSettings } from "../../../api/panel";
import { formatLongDay, localDate } from "../../../lib/time";
import s from "../../booking/booking.module.css";
import c from "../calendar.module.css";
import { Field } from "./Field";
import { cancelledNote, useGuardedChange } from "./guardedChange";
import st from "./settings.module.css";

const ZONES = ["Europe/Istanbul", "Europe/Berlin", "Europe/London", "Asia/Baku", "Europe/Nicosia"];

/** Owner only: the shop's details and booking rules, holidays, and deleting a customer's data. */
export function ShopPage() {
  const shop = useQuery({ queryKey: ["panel", "shop"], queryFn: settingsApi.shop });
  return (
    <main className={st.page}>
      <title>Dükkân ayarları</title>
      <h1 className={st.title}>Dükkân</h1>
      {shop.data ? <ShopForm initial={shop.data} /> : <p className={s.muted}>Yükleniyor…</p>}
      {shop.data && <Holidays timeZone={shop.data.timeZoneId} />}
      <ForgetCustomer />
    </main>
  );
}

function ShopForm({ initial }: { initial: ShopSettings }) {
  const queryClient = useQueryClient();
  const [form, setForm] = useState(initial);
  const [saved, setSaved] = useState(false);
  const text = (key: keyof ShopSettings) => (e: { target: { value: string } }) => (setSaved(false), setForm({ ...form, [key]: e.target.value }));
  const num = (key: keyof ShopSettings) => (e: { target: { value: string } }) =>
    (setSaved(false), setForm({ ...form, [key]: e.target.value === "" ? Number.NaN : Number(e.target.value) }));

  const save = useMutation({
    mutationFn: () =>
      settingsApi.saveShop({
        ...form,
        name: form.name.trim(),
        address: form.address?.trim() || null,
        phone: form.phone?.trim() || null,
      }),
    onSuccess: (next) => {
      setForm(next);
      setSaved(true);
      queryClient.setQueryData(["panel", "shop"], next);
      void queryClient.invalidateQueries({ queryKey: ["shop"] }); // public view: name, phone, rules
    },
  });
  const err = save.error instanceof ApiError ? save.error : undefined;

  return (
    <form
      className={st.form}
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        save.mutate();
      }}
    >
      <div className={st.grid2}>
        <Field id="shop-name" label="Dükkân adı" error={err?.field("name")}>
          <input value={form.name} onChange={text("name")} />
        </Field>
        <Field id="shop-phone" label="Telefon" error={err?.field("phone")} hint="Müşteriler değişiklik için bu numarayı arar.">
          <input type="tel" value={form.phone ?? ""} onChange={text("phone")} />
        </Field>
      </div>
      <Field id="shop-address" label="Adres" error={err?.field("address")}>
        <input value={form.address ?? ""} onChange={text("address")} />
      </Field>
      <div className={st.grid2}>
        <Field
          id="shop-cutoff"
          label="İptal ve değişiklik süresi (saat)"
          error={err?.field("cancellationCutoffHours")}
          hint="Müşteri randevudan en geç bu kadar saat önce online iptal edebilir."
        >
          <input type="number" min={0} max={72} value={Number.isNaN(form.cancellationCutoffHours) ? "" : form.cancellationCutoffHours} onChange={num("cancellationCutoffHours")} />
        </Field>
        <Field id="shop-horizon" label="Kaç gün sonrasına randevu alınır" error={err?.field("bookingHorizonDays")}>
          <input type="number" min={1} max={365} value={Number.isNaN(form.bookingHorizonDays) ? "" : form.bookingHorizonDays} onChange={num("bookingHorizonDays")} />
        </Field>
        <Field
          id="shop-lead"
          label="En erken randevu (dakika sonra)"
          error={err?.field("minLeadMinutes")}
          hint="Örneğin 60: şu an 10:00 ise en erken 11:00'e randevu alınır."
        >
          <input type="number" min={0} max={1440} value={Number.isNaN(form.minLeadMinutes) ? "" : form.minLeadMinutes} onChange={num("minLeadMinutes")} />
        </Field>
        <Field
          id="shop-retention"
          label="Müşteri bilgisi saklama süresi (ay)"
          error={err?.field("retentionMonths")}
          hint="Bu süreden eski randevulardaki ad ve iletişim bilgileri kendiliğinden silinir."
        >
          <input type="number" min={1} max={120} value={Number.isNaN(form.retentionMonths) ? "" : form.retentionMonths} onChange={num("retentionMonths")} />
        </Field>
        <Field id="shop-zone" label="Saat dilimi" error={err?.field("timeZoneId")}>
          <input list="zones" value={form.timeZoneId} onChange={text("timeZoneId")} />
        </Field>
        <datalist id="zones">
          {ZONES.map((z) => (
            <option key={z} value={z} />
          ))}
        </datalist>
      </div>
      {save.error && !err?.errors && <p role="alert" className={s.alert}>Kaydedilemedi. Tekrar dene.</p>}
      {err && Object.keys(err.errors).length === 0 && (
        <p role="alert" className={s.alert}>
          {err.title}
        </p>
      )}
      <div className={st.row}>
        <button type="submit" className={s.primary} disabled={save.isPending}>
          {save.isPending ? "Kaydediliyor…" : "Kaydet"}
        </button>
        <span role="status" className={st.saved}>
          {saved ? "Kaydedildi." : ""}
        </span>
      </div>
    </form>
  );
}

function Holidays({ timeZone }: { timeZone: string }) {
  const queryClient = useQueryClient();
  const holidays = useQuery({ queryKey: ["panel", "holidays"], queryFn: settingsApi.holidays });
  const [date, setDate] = useState("");
  const [name, setName] = useState("");
  const [notice, setNotice] = useState<string>();
  const today = localDate(new Date(), timeZone);

  const add = useGuardedChange(
    (args: { date: string; name: string | null }, cancel) => settingsApi.setHoliday(args.date, args.name, cancel),
    (result, args) => {
      void queryClient.invalidateQueries({ queryKey: ["panel", "holidays"] });
      void queryClient.invalidateQueries({ queryKey: ["slots"] });
      setDate("");
      setName("");
      setNotice(`${formatLongDay(args.date)} tatil olarak eklendi.${cancelledNote(result)}`);
    },
    timeZone,
  );
  const remove = useMutation({
    mutationFn: settingsApi.deleteHoliday,
    onSuccess: (_, d) => {
      void queryClient.invalidateQueries({ queryKey: ["panel", "holidays"] });
      setNotice(`${formatLongDay(d)} tatilden çıkarıldı.`);
    },
  });

  const upcoming = (holidays.data ?? []).filter((h) => h.date >= today);

  return (
    <section className={st.section} aria-labelledby="holidays-title">
      <h2 id="holidays-title">Tatil günleri</h2>
      <p className={st.lede}>Bu günlerde dükkân kapalı sayılır, online randevu alınmaz.</p>
      {upcoming.length > 0 ? (
        <ul className={st.list}>
          {upcoming.map((h) => (
            <li key={h.date}>
              <span className={st.grow}>
                <strong>{formatLongDay(h.date)}</strong> {h.name && <span className={st.meta}>{h.name}</span>}
              </span>
              <button
                type="button"
                className={st.textButton}
                data-tone="bad"
                disabled={remove.isPending}
                onClick={() => remove.mutate(h.date)}
                aria-label={`${formatLongDay(h.date)} tatilini kaldır`}
              >
                Kaldır
              </button>
            </li>
          ))}
        </ul>
      ) : (
        holidays.data && <p className={s.muted}>Yaklaşan tatil günü yok.</p>
      )}
      <form
        className={st.row}
        onSubmit={(e) => {
          e.preventDefault();
          if (date) add.submit({ date, name: name.trim() || null });
        }}
      >
        <label className="visually-hidden" htmlFor="holiday-date">
          Tatil tarihi
        </label>
        <input id="holiday-date" type="date" min={today} value={date} onChange={(e) => setDate(e.target.value)} className={c.select} style={{ width: "auto" }} />
        <label className="visually-hidden" htmlFor="holiday-name">
          Tatil adı
        </label>
        <input
          id="holiday-name"
          placeholder="Adı (isteğe bağlı), örn. Kurban Bayramı"
          value={name}
          onChange={(e) => setName(e.target.value)}
          className={c.select}
          style={{ width: "auto", flex: 1, minWidth: "12rem" }}
        />
        <button type="submit" className={s.primary} disabled={!date || add.isPending}>
          Tatil ekle
        </button>
      </form>
      {add.error && (
        <p role="alert" className={s.alert}>
          {add.error.field("date") ?? add.error.field("name") ?? add.error.title}
        </p>
      )}
      <p role="status" className={st.saved}>
        {notice}
      </p>
      {add.dialog}
    </section>
  );
}

function ForgetCustomer() {
  const [phone, setPhone] = useState("");
  const [confirming, setConfirming] = useState(false);
  const forget = useMutation({ mutationFn: () => settingsApi.anonymize(phone.trim()), onSuccess: () => setConfirming(false) });
  const err = forget.error instanceof ApiError ? forget.error : undefined;

  useEffect(() => {
    if (err) setConfirming(false);
  }, [err]);

  return (
    <section className={st.section} aria-labelledby="forget-title">
      <h2 id="forget-title">Müşteri verisini sil</h2>
      <p className={st.lede}>
        Bir müşteri bilgilerinin silinmesini isterse (KVKK) telefon numarasını yaz. O numaraya ait bütün randevulardaki ad, telefon ve
        e-posta silinir; gelecekteki randevuları iptal edilir. Randevu sayıları istatistikte kalır.
      </p>
      <div className={st.row}>
        <label className="visually-hidden" htmlFor="forget-phone">
          Müşterinin telefonu
        </label>
        <input
          id="forget-phone"
          type="tel"
          placeholder="0532 123 45 67"
          value={phone}
          onChange={(e) => (setPhone(e.target.value), setConfirming(false), forget.reset())}
          className={c.select}
          style={{ width: "auto", minWidth: "12rem" }}
          aria-invalid={err?.field("phone") ? true : undefined}
          aria-describedby={err?.field("phone") ? "forget-phone-error" : undefined}
        />
        {!confirming && (
          <button type="button" className={c.dangerQuiet} disabled={phone.replace(/\D/g, "").length < 10} onClick={() => setConfirming(true)}>
            Verileri sil
          </button>
        )}
      </div>
      {err?.field("phone") && (
        <p id="forget-phone-error" className={s.fieldError}>
          {err.field("phone")}
        </p>
      )}
      {confirming && (
        <div className={c.confirm}>
          <p>
            <strong>{phone}</strong> numarasına ait bilgiler kalıcı olarak silinecek. Bu işlem geri alınamaz. Emin misin?
          </p>
          <div className={c.sheetActions}>
            <button type="button" className={c.danger} disabled={forget.isPending} onClick={() => forget.mutate()}>
              {forget.isPending ? "Siliniyor…" : "Evet, kalıcı olarak sil"}
            </button>
            <button type="button" className={c.quiet} onClick={() => setConfirming(false)}>
              Vazgeç
            </button>
          </div>
        </div>
      )}
      <p role="status" className={st.saved}>
        {forget.data &&
          (forget.data.anonymizedAppointments === 0
            ? "Bu numarayla kayıtlı randevu bulunamadı."
            : `${forget.data.anonymizedAppointments} randevudaki bilgiler silindi.${
                forget.data.cancelledAppointments > 0 ? ` ${forget.data.cancelledAppointments} gelecek randevu iptal edildi.` : ""
              }`)}
      </p>
    </section>
  );
}
