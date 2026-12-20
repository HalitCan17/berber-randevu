import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { createBrowserRouter, RouterProvider } from "react-router";
import { BookingPage } from "./features/booking/BookingPage";
import { ManagePage } from "./features/manage/ManagePage";
import { NotFoundPage } from "./features/NotFoundPage";
import { CalendarPage } from "./features/panel/CalendarPage";
import { InvitePage } from "./features/panel/InvitePage";
import { LoginPage } from "./features/panel/LoginPage";
import { OwnerOnly, PanelLayout } from "./features/panel/PanelLayout";
import { BarberPage } from "./features/panel/settings/BarberPage";
import { BarbersPage } from "./features/panel/settings/BarbersPage";
import { MessagesPage } from "./features/panel/settings/MessagesPage";
import { ServicesPage } from "./features/panel/settings/ServicesPage";
import { ShopPage } from "./features/panel/settings/ShopPage";
import { StatsPage } from "./features/panel/settings/StatsPage";
import "./styles/global.css";

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000, // slots change as people book; refresh at least every half minute
      refetchOnWindowFocus: true,
      retry: 1,
    },
  },
});

const router = createBrowserRouter([
  { path: "/", element: <BookingPage /> },
  { path: "/randevu/:token", element: <ManagePage /> },
  { path: "/panel/giris", element: <LoginPage /> },
  { path: "/davet/:token", element: <InvitePage /> },
  {
    path: "/panel",
    element: <PanelLayout />,
    children: [
      { index: true, element: <CalendarPage /> },
      { path: "berberler", element: <OwnerOnly><BarbersPage /></OwnerOnly> },
      { path: "berberler/:id", element: <BarberPage /> },
      { path: "hizmetler", element: <OwnerOnly><ServicesPage /></OwnerOnly> },
      { path: "dukkan", element: <OwnerOnly><ShopPage /></OwnerOnly> },
      { path: "istatistik", element: <StatsPage /> },
      { path: "mesajlar", element: <OwnerOnly><MessagesPage /></OwnerOnly> },
      { path: "*", element: <NotFoundPage /> },
    ],
  },
  { path: "*", element: <NotFoundPage /> },
]);

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router} />
    </QueryClientProvider>
  </StrictMode>,
);
