/**
 * @date 2026-12-06
 * @purpose React 19 application bootstrap with stale-deploy Vite preload recovery and bfcache focus revalidation.
 */
import "./lib/zodCspConfig";
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import "./index.css";
import { App } from "./App";

const PRELOAD_RELOAD_KEY = "teamup.vitePreloadReloadAt";

// Auto-recover seamlessly once when a new Vercel deployment replaces hashed lazy chunks on an already-open tab.
window.addEventListener("vite:preloadError", (event) => {
  try {
    const last = Number(window.sessionStorage.getItem(PRELOAD_RELOAD_KEY) ?? "0");
    if (!last || Date.now() - last > 60_000) {
      event.preventDefault();
      window.sessionStorage.setItem(PRELOAD_RELOAD_KEY, String(Date.now()));
      window.location.reload();
    }
  } catch {
    // Allow ErrorBoundary fallback when sessionStorage is unavailable.
  }
});

// Trigger TanStack Query background refresh when browser restores a stale tab from back/forward cache (bfcache).
window.addEventListener("pageshow", (event) => {
  if (event.persisted) {
    window.dispatchEvent(new Event("focus"));
  }
});

const rootEl = document.getElementById("root");
if (!rootEl) {
  throw new Error("Root element #root not found in index.html.");
}

createRoot(rootEl).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
