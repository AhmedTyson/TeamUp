/**
 * @date 2026-12-06
 * @purpose Unified dark-surface page loading skeleton used by route-level Suspense fallbacks (PDF-13).
 */
import { Skeleton, SkeletonCard } from "./Skeleton";

export function PageSkeleton() {
  return (
    <div
      role="status"
      aria-live="polite"
      aria-label="Loading workspace"
      className="mx-auto w-full max-w-6xl space-y-6 py-4"
    >
      <div className="space-y-3 rounded-3xl border border-white/[0.085] bg-[#1b1d26] p-6 sm:p-8">
        <Skeleton className="h-3 w-28" />
        <Skeleton className="h-8 w-64 max-w-full" />
        <Skeleton className="h-4 w-96 max-w-full" />
      </div>
      <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
        <SkeletonCard />
        <SkeletonCard />
        <SkeletonCard />
      </div>
      <span className="sr-only">Loading workspace…</span>
    </div>
  );
}
