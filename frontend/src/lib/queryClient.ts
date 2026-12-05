/**
 * @date 2026-11-21
 * @purpose Factory creating a configured TanStack QueryClient with TeamUp-aware retry and cache defaults.
 */
import { QueryClient } from "@tanstack/react-query";
import { ApiClientError } from "@/api/client";

const NON_RETRYABLE_STATUSES = new Set([400, 401, 403, 404, 409, 422, 429]);

export function shouldRetryApiError(failureCount: number, error: unknown): boolean {
  if (failureCount >= 1) {
    return false;
  }
  if (error instanceof ApiClientError && NON_RETRYABLE_STATUSES.has(error.statusCode)) {
    return false;
  }
  return true;
}

/** Semantic cache freshness presets (catalog rarely changes, dashboards moderate, live indicators fresh). */
export const QUERY_CACHE = {
  CATALOG: { staleTime: 10 * 60_000, refetchOnWindowFocus: false as const },
  DASHBOARD: { staleTime: 60_000, refetchOnWindowFocus: false as const },
  LIVE: { staleTime: 15_000, refetchOnWindowFocus: true as const },
} as const;

export function createAppQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        gcTime: 5 * 60_000,
        retry: shouldRetryApiError,
        refetchOnWindowFocus: false,
      },
      mutations: {
        retry: false,
      },
    },
  });
}
