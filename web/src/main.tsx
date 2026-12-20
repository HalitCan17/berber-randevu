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
import { PanelLayout } from "./features/panel/PanelLayout";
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
