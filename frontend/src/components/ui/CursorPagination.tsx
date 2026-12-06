/**
 * @date 2026-12-06
 * @purpose Keyset (cursor-based) pagination control eliminating SQL OFFSET scans with accessible Previous/Next controls, First-page reset, page-size selector, and background fetch telemetry.
 */
import { ChevronLeft, ChevronRight, ChevronsLeft, Loader2 } from "lucide-react";
import { cn } from "@/lib/cn";
import { Button } from "./Button";

export interface CursorPaginationProps {
  /** 1-based visual page counter maintained by the caller for range telemetry. */
  page: number;
  pageSize: number;
  itemCount: number;
  totalCount?: number;
  hasNextPage: boolean;
  hasPreviousPage: boolean;
  nextCursor?: string | null;
  previousCursor?: string | null;
  isFetching?: boolean;
  pageSizeOptions?: readonly number[];
  onNext: (cursor: string) => void;
  onPrevious: (cursor: string) => void;
  onFirst?: () => void;
  onPageSizeChange?: (pageSize: number) => void;
  className?: string;
}

export function CursorPagination({
  page,
  pageSize,
  itemCount,
  totalCount,
  hasNextPage,
  hasPreviousPage,
  nextCursor,
  previousCursor,
  isFetching = false,
  pageSizeOptions,
  onNext,
  onPrevious,
  onFirst,
  onPageSizeChange,
  className,
}: CursorPaginationProps) {
  const safePage = Math.max(1, page);
  const canPrev = hasPreviousPage && Boolean(previousCursor) && !isFetching;
  const canNext = hasNextPage && Boolean(nextCursor) && !isFetching;

  const rangeStart = itemCount > 0 ? (safePage - 1) * pageSize + 1 : 0;
  const rangeEnd = itemCount > 0 ? rangeStart + itemCount - 1 : 0;
  const clampedEnd = totalCount !== undefined ? Math.min(rangeEnd, totalCount) : rangeEnd;

  return (
    <nav
      aria-label="Keyset pagination"
      className={cn(
        "flex flex-col items-center justify-between gap-3 pt-2 sm:flex-row",
        className,
      )}
    >
      <div className="flex flex-wrap items-center justify-center gap-2 text-xs text-[#9ca3af] tabular-nums sm:justify-start sm:gap-3">
        {totalCount !== undefined ? (
          <span>
            Showing <strong className="text-white">{rangeStart}</strong>–
            <strong className="text-white">{clampedEnd}</strong> of{" "}
            <strong className="text-white">{totalCount}</strong>
          </span>
        ) : (
          <span>
            Page <strong className="text-white">{safePage}</strong> ({itemCount} shown)
          </span>
        )}

        {isFetching && (
          <span className="inline-flex items-center gap-1 text-[#d3fb52]" role="status" aria-live="polite">
            <Loader2 className="size-3 animate-spin" aria-hidden="true" />
            <span>Updating</span>
          </span>
        )}

        {pageSizeOptions && pageSizeOptions.length > 0 && onPageSizeChange && (
          <label className="inline-flex items-center gap-1.5">
            <span>Rows:</span>
            <select
              aria-label="Items per page"
              value={pageSize}
              disabled={isFetching}
              onChange={(e) => onPageSizeChange(Number(e.target.value))}
              className="rounded-lg border border-white/12 bg-[#14151c] px-2 py-1 text-xs text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52] disabled:opacity-50"
            >
              {pageSizeOptions.map((option) => (
                <option key={option} value={option} className="bg-[#1b1d26]">
                  {option}
                </option>
              ))}
            </select>
          </label>
        )}
      </div>

      <div className="flex flex-wrap items-center justify-center gap-1.5">
        {onFirst && safePage > 1 && (
          <Button
            variant="secondary"
            size="sm"
            disabled={isFetching}
            onClick={onFirst}
            aria-label="First page"
          >
            <ChevronsLeft className="size-3.5" aria-hidden="true" />
            <span className="hidden sm:inline">First</span>
          </Button>
        )}

        <Button
          variant="secondary"
          size="sm"
          disabled={!canPrev}
          onClick={() => {
            if (previousCursor) onPrevious(previousCursor);
          }}
          aria-label="Previous page"
        >
          <ChevronLeft className="size-3.5" aria-hidden="true" />
          <span>Previous</span>
        </Button>

        <span
          aria-current="page"
          className="inline-flex min-w-[2rem] items-center justify-center rounded-lg border border-white/10 bg-[#14151c] px-2.5 py-1 text-xs font-medium text-white tabular-nums"
        >
          {safePage}
        </span>

        <Button
          variant="secondary"
          size="sm"
          disabled={!canNext}
          onClick={() => {
            if (nextCursor) onNext(nextCursor);
          }}
          aria-label="Next page"
        >
          <span>Next</span>
          <ChevronRight className="size-3.5" aria-hidden="true" />
        </Button>
      </div>
    </nav>
  );
}
