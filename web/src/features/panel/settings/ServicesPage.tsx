import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ApiError } from "../../../api/client";
import { panelApi, settingsApi, type PanelService, type ServiceInput } from "../../../api/panel";
import { formatDuration, formatPrice } from "../../../lib/time";
import s from "../../booking/booking.module.css";
import { Sheet } from "../Sheet";
import { Field } from "./Field";
import st from "./settings.module.css";

/** Owner only: the price list customers pick from. */
export function ServicesPage() {
  const services = useQuery({ queryKey: ["panel", "services"], queryFn: panelApi.services });
  const [editing, setEditing] = useState<PanelService | "new">();
  const [notice, setNotice] = useState<string>();

  return (
    <main className={st.page}>
      <title>Hizmetler</title>
      <div className={st.row} style={{ justifyContent: "space-between" }}>
        <h1 className={st.title}>Hizmetler</h1>
        <button type="button" className={s.primary} onClick={() => setEditing("new")}>
          Hizmet ekle
        </button>
      </div>
      <p className={st.lede}>
        Müşteriler randevu alırken bu listeden seçer. Kaldırmak yerine pasif yap: geçmiş randevular ve istatistikler bozulmaz.
      </p>
      <p role="status" className={st.saved}>
        {notice}
      </p>
      {services.data && services.data.length === 0 && <p className={s.empty}>Henüz hizmet yok. İlk hizmetini ekle.</p>}
      {services.data && services.data.length > 0 && (
        <ul className={st.list}>
          {services.data.map((x) => (
            <li key={x.id}>
              <span className={st.grow}>
                <strong>{x.name}</strong> {!x.isActive && <span className={st.tag} data-tone="off">Pasif</span>}
              </span>
              <span className={st.meta}>{formatDuration(x.durationMinutes)}</span>
              <span style={{ minWidth: "4.5rem", textAlign: "right", fontWeight: 650 }}>{formatPrice(x.priceTry)}</span>
              <button type="button" className={st.textButton} onClick={() => setEditing(x)} aria-label={`${x.name} hizmetini düzenle`}>
                Düzenle
              </button>
            </li>
          ))}
        </ul>
      )}
      {editing && (
        <ServiceSheet
          service={editing === "new" ? undefined : editing}
          onClose={() => setEditing(undefined)}
          onSaved={(saved, isNew) => {
            setEditing(undefined);
            setNotice(isNew ? `${saved.name} eklendi.` : `${saved.name} kaydedildi.`);
          }}
        />
      )}
    </main>
  );
}

function ServiceSheet(props: { service?: PanelService; onClose: () => void; onSaved: (s: PanelService, isNew: boolean) => void }) {
  const { service, onClose, onSaved } = props;
  const queryClient = useQueryClient();
  const [form, setForm] = useState({
    name: service?.name ?? "",
    duration: String(service?.durationMinutes ?? 30),
    price: String(service?.priceTry ?? ""),
    isActive: service?.isActive ?? true,
  });

  const save = useMutation({
    mutationFn: () => {
      const input: ServiceInput = {
        name: form.name.trim(),
        durationMinutes: Number(form.duration),
        priceTry: Number(form.price.replace(",", ".")),
        isActive: form.isActive,
      };
      return service ? settingsApi.saveService(service.id, input) : settingsApi.addService(input);
    },
    onSuccess: (saved) => {
      void queryClient.invalidateQueries({ queryKey: ["panel", "services"] });
      void queryClient.invalidateQueries({ queryKey: ["services"] }); // the public price list
      onSaved(saved, !service);
    },
  });
  const err = save.error instanceof ApiError ? save.error : undefined;

  return (
    <Sheet title={service ? "Hizmeti düzenle" : "Hizmet ekle"} onClose={onClose}>
      <form
        className={st.form}
        noValidate
        onSubmit={(e) => {
          e.preventDefault();
          save.mutate();
        }}
      >
        <Field id="svc-name" label="Adı" error={err?.field("name")}>
          <input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
        </Field>
        <div className={st.grid2}>
          <Field id="svc-duration" label="Süre (dakika)" error={err?.field("durationMinutes")} hint="5'in katı olsun.">
            <input type="number" min={5} max={480} step={5} value={form.duration} onChange={(e) => setForm({ ...form, duration: e.target.value })} />
          </Field>
          <Field id="svc-price" label="Fiyat (TL)" error={err?.field("priceTry")}>
            <input inputMode="decimal" value={form.price} onChange={(e) => setForm({ ...form, price: e.target.value })} />
          </Field>
        </div>
        <label className={st.row}>
          <input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} />
          Online randevuda görünsün
        </label>
        {err && Object.keys(err.errors).length === 0 && (
          <p role="alert" className={s.alert}>
            {err.title}
          </p>
        )}
        <button type="submit" className={s.primary} disabled={save.isPending}>
          {save.isPending ? "Kaydediliyor…" : "Kaydet"}
        </button>
      </form>
    </Sheet>
  );
}
