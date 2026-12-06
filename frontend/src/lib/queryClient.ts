/**
 * @date 2026-11-21
 * @purpose Factory creating a configured TanStack QueryClient with TeamUp-aware retry and cache defaults.
 */
import { QueryClient } from "@tanstack/react-query";
import { ApiClientError } from "@/api/client";

const NON_RETRYABLE_STATUSES = new Set([400, 401, 403, 404, 409, 422, 429]);
const COLD_START_RETRY_STATUSES = new Set([0, 502, 503, 504]);

export function shouldRetryApiError(failureCount: number, error: unknown): boolean {
  if (error instanceof ApiClientError && NON_RETRYABLE_STATUSES.has(error.statusCode)) {
    return false;
  }
  // Allow one extra retry for transient network / MonsterASP.NET IIS cold-start blips (0, 502, 503, 504).
  if (error instanceof ApiClientError && COLD_START_RETRY_STATUSES.has(error.statusCode)) {
    return failureCount < 2;
  }
  return failureCount < 1;
}

/** Semantic cache freshness presets (catalog rarely changes, dashboards/lists auto-revalidate in background on tab focus). */
export const QUERY_CACHE = {
  CATALOG: { staleTime: 10 * 60_000, refetchOnWindowFocus: false as const },
  DASHBOARD: { staleTime: 60_000, refetchOnWindowFocus: true as const },
  LIVE: { staleTime: 15_000, refetchOnWindowFocus: true as const },
} as const;

export function createAppQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        gcTime: 5 * 60_000,
        retry: shouldRetryApiError,
        retryDelay: (attempt) => Math.min(1500 * 2 ** attempt, 6000),
        // Automatically refresh stale data silently when returning to the tab or regaining connectivity (stale-while-revalidate).
        refetchOnWindowFocus: true,
        refetchOnReconnect: true,
      },
      mutations: {
        retry: false,
      },
    },
  });
}
