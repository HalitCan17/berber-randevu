/// <reference types="vitest/config" />
import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// In development the API runs separately (dotnet run, http://localhost:5065) and Vite forwards
// /api to it, so the browser sees one origin and the auth cookie just works.
// In production the build lands in the API's wwwroot and ASP.NET serves both from one container.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      "/api": { target: "http://localhost:5065", changeOrigin: false },
    },
  },
  build: {
    outDir: "../src/Berber.Api/wwwroot",
    emptyOutDir: true,
  },
  test: {
    environment: "jsdom",
    globals: true,
    setupFiles: ["./src/test/setup.ts"],
    css: { modules: { classNameStrategy: "non-scoped" } },
  },
});
