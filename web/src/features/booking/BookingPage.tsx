import { useEffect, useMemo, useRef, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { bookingApi, type BookingConfirmation, type Service } from "../../api/booking";
import { ApiError } from "../../api/client";
import { formatLongDay, formatTime, localDate, upcomingDates } from "../../lib/time";
import { ShopSign } from "./ShopSign";
import { ServicePicker } from "./ServicePicker";
import { BarberPicker, ANY } from "./BarberPicker";
import { DayPicker } from "./DayPicker";
import { SlotWall } from "./SlotWall";
import { DetailsForm, emptyDetails, validateDetails, type Details, type FieldErrors } from "./DetailsForm";
import { Confirmation } from "./Confirmation";
import s from "./booking.module.css";

const FORM_ID = "booking-details";

/**
 * The customer's booking flow on one page: each answer opens the next question, and the bar at the
 * bottom always shows what has been picked so far.
 */
export function BookingPage() {
  const queryClient = useQueryClient();
  const shop = useQuery({ queryKey: ["shop"], queryFn: bookingApi.shop });
  const services = useQuery({ queryKey: ["services"], queryFn: bookingApi.services });

  const [serviceId, setServiceId] = useState<string>();
  const [barberId, setBarberId] = useState<string>(ANY);
  const [date, setDate] = useState<string>();
  const [slotStart, setSlotStart] = useState<string>();
  const [details, setDetails] = useState<Details>(emptyDetails);
  const [fieldErrors, setFieldErrors] = useState<FieldErrors>({});
  const [wallMessage, setWallMessage] = useState<string>();
  const [formMessage, setFormMessage] = useState<string>();
  const [confirmation, setConfirmation] = useState<BookingConfirmation>();
  // Once the form has appeared it stays, even if the time is cleared (e.g. someone else took it).
  const [showDetails, setShowDetails] = useState(false);

  const timeZone = shop.data?.timeZoneId ?? "Europe/Istanbul";
  const dates = useMemo(
    () => (shop.data ? upcomingDates(new Date(), timeZone, Math.min(shop.data.bookingHorizonDays + 1, 31)) : []),
    [shop.data, timeZone],
  );
  const day = date ?? dates[0];
  const service = services.data?.find((x) => x.id === serviceId);

  const barbers = useQuery({
    queryKey: ["barbers", serviceId],
    queryFn: () => bookingApi.barbers(serviceId!),
    enabled: !!serviceId,
  });
  const barberParam = barberId === ANY ? null : barberId;
  const slotsKey = ["slots", serviceId, barberParam, day];
  const slots = useQuery({
    queryKey: slotsKey,
    queryFn: () => bookingApi.slots(serviceId!, barberParam, day!),
    enabled: !!serviceId && !!day,
  });

  // A barber who doesn't offer the newly chosen service can't stay selected.
  useEffect(() => {
    if (barbers.data && barberId !== ANY && !barbers.data.some((b) => b.id === barberId)) setBarberId(ANY);
  }, [barbers.data, barberId]);

  // Any change upstream invalidates the chosen time.
  const clearSlot = () => {
    setSlotStart(undefined);
    setWallMessage(undefined);
  };

  const book = useMutation({
    mutationFn: bookingApi.book,
    onSuccess: (result) => {
      setConfirmation(result);
      window.scrollTo({ top: 0 });
    },
    onError: (error) => {
      if (!(error instanceof ApiError)) {
        setFormMessage("Beklenmeyen bir hata oluştu. Tekrar dene.");
        return;
      }
      if (error.code === "slot_taken") {
        setSlotStart(undefined);
        setWallMessage(error.title);
        void queryClient.invalidateQueries({ queryKey: ["slots"] });
        wallRef.current?.scrollIntoView({ behavior: "smooth", block: "center" });
        return;
      }
      if (Object.keys(error.errors).length > 0) {
        setFieldErrors(Object.fromEntries(Object.entries(error.errors).map(([k, v]) => [k, v[0]])));
        return;
      }
      setFormMessage(error.title);
    },
  });

  const wallRef = useRef<HTMLDivElement>(null);
  const detailsRef = useRef<HTMLElement>(null);

  const submit = () => {
    setFormMessage(undefined);
    const errors = validateDetails(details);
    setFieldErrors(errors);
    if (Object.keys(errors).length > 0 || !service || !slotStart) return;
    book.mutate({
      serviceId: service.id,
      barberId: barberParam,
      startUtc: slotStart,
      name: details.name.trim(),
      phone: details.phone.trim(),
      email: details.email.trim(),
      kvkkConsent: details.consent,
    });
  };

  if (confirmation && shop.data) {
    return (
      <div className={s.page}>
        <ShopSign shop={shop.data} />
        <Confirmation booking={confirmation} shop={shop.data} />
      </div>
    );
  }

  const barberName =
    barberId === ANY ? "Fark etmez" : barbers.data?.find((b) => b.id === barberId)?.displayName;

  return (
    <div className={s.page}>
      {shop.data ? <ShopSign shop={shop.data} /> : <div className={s.signPlaceholder} aria-busy="true" />}

      <main className={s.flow}>
        {services.isError || shop.isError ? (
          <p role="alert" className={s.alert}>
            Randevu bilgileri yüklenemedi. Sayfayı yenileyip tekrar dene.
          </p>
        ) : (
          <ServicePicker
            services={services.data}
            value={serviceId}
            onChange={(id) => {
              setServiceId(id);
              clearSlot();
            }}
          />
        )}

        {service && (
          <BarberPicker
            barbers={barbers.data}
            value={barberId}
            onChange={(id) => {
              setBarberId(id);
              clearSlot();
            }}
          />
        )}

        {service && day && (
          <section className={s.step} aria-labelledby="when-title">
            <h2 id="when-title">Hangi gün, kaçta?</h2>
            <DayPicker
              dates={dates}
              value={day}
              onChange={(d) => {
                setDate(d);
                clearSlot();
              }}
            />
            <div ref={wallRef}>
              <SlotWall
                slots={slots.data}
                loading={slots.isPending}
                failed={slots.isError}
                timeZone={timeZone}
                value={slotStart}
                message={wallMessage}
                dayLabel={formatLongDay(day)}
                anyBarber={barberId === ANY}
                onChange={(start: string) => {
                  setSlotStart(start);
                  setWallMessage(undefined);
                  if (!showDetails) {
                    setShowDetails(true);
                    requestAnimationFrame(() => detailsRef.current?.scrollIntoView({ behavior: "smooth", block: "start" }));
                  }
                }}
              />
            </div>
          </section>
        )}

        {service && showDetails && (
          <DetailsForm
            ref={detailsRef}
            id={FORM_ID}
            value={details}
            errors={fieldErrors}
            message={formMessage}
            onChange={(next) => setDetails(next)}
            onSubmit={submit}
          />
        )}
      </main>

      {service && (
        <SummaryBar
          service={service}
          barberName={barberName}
          slotStart={slotStart}
          timeZone={timeZone}
          busy={book.isPending}
        />
      )}
    </div>
  );
}

function SummaryBar(props: {
  service: Service;
  barberName?: string;
  slotStart?: string;
  timeZone: string;
  busy: boolean;
}) {
  const { service, barberName, slotStart, timeZone, busy } = props;
  const when = slotStart ? `${formatLongDay(localDate(new Date(slotStart), timeZone))} ${formatTime(slotStart, timeZone)}` : null;
  return (
    <div className={s.summary}>
      <p className={s.summaryText} role="status">
        {[service.name, barberName, when].filter(Boolean).join(", ")}
      </p>
      <button type="submit" form={FORM_ID} className={s.primary} disabled={!slotStart || busy}>
        {!slotStart ? "Saat seç" : busy ? "Randevu alınıyor…" : "Randevuyu al"}
      </button>
    </div>
  );
}
