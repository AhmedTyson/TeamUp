/**
 * @date 2026-12-06
 * @purpose Root and route-level React ErrorBoundary with single-shot stale-chunk auto-reload and best-effort zero-SaaS telemetry reporting to /api/v1/client-errors.
 * Note: React requires a class component specifically for getDerivedStateFromError / componentDidCatch error boundaries.
 */
import { AlertTriangle, Home, RefreshCw } from "lucide-react";
import { Component, type ErrorInfo, type ReactNode } from "react";
import { env } from "@/lib/env";

const CHUNK_RELOAD_KEY = "teamup.chunkReloadAttempted";

export interface ErrorBoundaryProps {
  children: ReactNode;
  variant?: "root" | "route";
  /** Changes to resetKey (e.g. location.pathname) automatically clear a caught route error. */
  resetKey?: string;
}

interface ErrorBoundaryState {
  hasError: boolean;
  errorMessage: string;
}

function isChunkLoadFailure(error: Error): boolean {
  const msg = `${error.name}: ${error.message}`;
  return (
    /ChunkLoadError/i.test(msg) ||
    /Failed to fetch dynamically imported module/i.test(msg) ||
    /Importing a module script failed/i.test(msg) ||
    /error loading dynamically imported module/i.test(msg)
  );
}

function reportClientError(error: Error, componentStack?: string | null) {
  if (typeof window === "undefined" || typeof fetch !== "function" || import.meta.env.VITEST) {
    return;
  }
  try {
    const base = env.apiBaseUrl.trim().replace(/\/+$/, "");
    const url = `${base}/api/v1/client-errors`;
    const body = JSON.stringify({
      message: `${error.name}: ${error.message}`.slice(0, 300),
      route: window.location.pathname.slice(0, 160),
      componentStack: (componentStack ?? "").slice(0, 500),
      buildVersion: "web-v1",
    });
    void fetch(url, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body,
      keepalive: true,
    }).catch(() => undefined);
  } catch {
    // Telemetry is strictly best-effort and must never throw inside an error boundary.
  }
}

export class ErrorBoundary extends Component<ErrorBoundaryProps, ErrorBoundaryState> {
  state: ErrorBoundaryState = { hasError: false, errorMessage: "" };

  static getDerivedStateFromError(error: Error): ErrorBoundaryState {
    return {
      hasError: true,
      errorMessage: error.message || "An unexpected interface error occurred.",
    };
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    if (isChunkLoadFailure(error) && typeof window !== "undefined") {
      try {
        const lastAttempt = window.sessionStorage.getItem(CHUNK_RELOAD_KEY);
        const now = Date.now();
        if (!lastAttempt || now - Number(lastAttempt) > 60_000) {
          window.sessionStorage.setItem(CHUNK_RELOAD_KEY, String(now));
          window.location.reload();
          return;
        }
      } catch {
        // Ignore sessionStorage restrictions.
      }
    }

    reportClientError(error, info.componentStack);
  }

  componentDidUpdate(prevProps: ErrorBoundaryProps) {
    if (this.state.hasError && prevProps.resetKey !== this.props.resetKey) {
      this.setState({ hasError: false, errorMessage: "" });
    }
  }

  private handleReset = () => {
    this.setState({ hasError: false, errorMessage: "" });
  };

  private handleReload = () => {
    if (typeof window !== "undefined") {
      window.location.reload();
    }
  };

  render() {
    if (!this.state.hasError) {
      return this.props.children;
    }

    const isRoot = this.props.variant === "root";
    return (
      <div
        role="alert"
        className={
          isRoot
            ? "flex min-h-screen items-center justify-center bg-[#14151c] p-6 text-white"
            : "flex min-h-[50vh] items-center justify-center p-6 text-white"
        }
      >
        <div className="w-full max-w-md space-y-5 rounded-3xl border border-white/10 bg-[#1b1d26] p-7 text-center shadow-2xl">
          <div className="mx-auto inline-flex size-12 items-center justify-center rounded-2xl border border-amber-400/30 bg-amber-400/10 text-amber-300">
            <AlertTriangle className="size-6" aria-hidden="true" />
          </div>
          <div className="space-y-2">
            <h1 className="text-xl font-bold text-white" style={{ fontFamily: "var(--font-heading)" }}>
              Something went wrong
            </h1>
            <p className="text-sm leading-relaxed text-[#9ca3af]">
              {isRoot
                ? "TeamUp encountered an unexpected error. Refresh the page to restore your workspace."
                : "This view ran into an unexpected error. Your navigation bar and session are intact."}
            </p>
          </div>
          <div className="flex flex-wrap items-center justify-center gap-2.5">
            {!isRoot && (
              <button
                type="button"
                onClick={this.handleReset}
                className="inline-flex min-h-[40px] cursor-pointer items-center gap-2 rounded-xl bg-[#d3fb52] px-4 py-2 text-sm font-semibold text-[#14151c] transition hover:bg-[#deff6e]"
              >
                <RefreshCw className="size-4" aria-hidden="true" />
                Try again
              </button>
            )}
            <button
              type="button"
              onClick={this.handleReload}
              className="inline-flex min-h-[40px] cursor-pointer items-center gap-2 rounded-xl border border-white/15 bg-[#14151c] px-4 py-2 text-sm font-semibold text-white transition hover:border-[#d3fb52]/50"
            >
              <RefreshCw className="size-4" aria-hidden="true" />
              Reload page
            </button>
            <a
              href="/"
              className="inline-flex min-h-[40px] items-center gap-2 rounded-xl border border-white/10 px-4 py-2 text-sm font-medium text-white/80 transition hover:text-[#d3fb52]"
            >
              <Home className="size-4" aria-hidden="true" />
              Home
            </a>
          </div>
        </div>
      </div>
    );
  }
}
