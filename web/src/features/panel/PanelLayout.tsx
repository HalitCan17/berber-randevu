import { createContext, useContext } from "react";
import { Navigate, NavLink, Outlet, useLocation, useNavigate } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { bookingApi } from "../../api/booking";
import { ApiError, resetCsrf } from "../../api/client";
import { authApi, type Me } from "../../api/panel";
import p from "./panel.module.css";

const MeContext = createContext<Me | null>(null);

/** The signed-in staff member; only usable below PanelLayout. */
export function useMe(): Me {
  const me = useContext(MeContext);
  if (!me) throw new Error("useMe outside the panel");
  return me;
}

export const meQuery = { queryKey: ["me"], queryFn: authApi.me, retry: false, staleTime: 5 * 60_000 } as const;

/** Wraps pages only the shop owner may open. */
export function OwnerOnly({ children }: { children: React.ReactNode }) {
  const me = useMe();
  return me.role === "Owner" ? children : (
    <main className={p.centered}>
      <p role="alert">Bu sayfa yalnızca dükkân sahibi içindir.</p>
    </main>
  );
}

/** Frame for every signed-in page; sends anyone without a session to the sign-in page. */
export function PanelLayout() {
  const location = useLocation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const me = useQuery(meQuery);
  const shop = useQuery({ queryKey: ["shop"], queryFn: bookingApi.shop });

  const logout = useMutation({
    mutationFn: authApi.logout,
    onSettled: () => {
      resetCsrf();
      queryClient.clear();
      void navigate("/panel/giris", { replace: true });
    },
  });

  if (me.isError) {
    if (me.error instanceof ApiError && me.error.status === 401) {
      const next = encodeURIComponent(location.pathname + location.search);
      return <Navigate to={`/panel/giris?next=${next}`} replace />;
    }
    return (
      <main className={p.centered}>
        <p role="alert">Panel yüklenemedi. Sayfayı yenileyip tekrar dene.</p>
      </main>
    );
  }
  if (!me.data) return <div className={p.bar} aria-busy="true" />;

  return (
    <MeContext.Provider value={me.data}>
      <title>{`Panel, ${shop.data?.name ?? "Berber"}`}</title>
      <header className={p.bar}>
        <span className={p.barName}>{shop.data?.name ?? "Panel"}</span>
        <nav className={p.nav} aria-label="Panel">
          <NavLink to="/panel" end>
            Takvim
          </NavLink>
          {me.data.role === "Owner" ? (
            <>
              <NavLink to="/panel/berberler">Berberler</NavLink>
              <NavLink to="/panel/hizmetler">Hizmetler</NavLink>
              <NavLink to="/panel/dukkan">Dükkân</NavLink>
              <NavLink to="/panel/istatistik">İstatistik</NavLink>
              <NavLink to="/panel/mesajlar">Mesajlar</NavLink>
            </>
          ) : (
            <>
              {me.data.barberId && <NavLink to={`/panel/berberler/${me.data.barberId}`}>Saatlerim</NavLink>}
              <NavLink to="/panel/istatistik">İstatistik</NavLink>
            </>
          )}
        </nav>
        <span className={p.who}>{me.data.email}</span>
        <button type="button" className={p.barButton} onClick={() => logout.mutate()} disabled={logout.isPending}>
          Çıkış yap
        </button>
      </header>
      <Outlet />
    </MeContext.Provider>
  );
}
