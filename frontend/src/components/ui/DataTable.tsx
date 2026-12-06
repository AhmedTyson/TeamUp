/**
 * @date 2026-12-06
 * @purpose Generic responsive DataTable primitive with loading skeletons, keyboard-accessible row click, background fetch overlay, optional sticky first column, and mobile scroll-fade hint.
 */
import type { KeyboardEvent, ReactNode } from "react";
import { cn } from "@/lib/cn";
import { Skeleton } from "./Skeleton";

export interface DataTableColumn<T> {
  key: string;
  header: ReactNode;
  cell: (row: T, index: number) => ReactNode;
  headerClassName?: string;
  cellClassName?: string;
}

export interface DataTableProps<T> {
  columns: readonly DataTableColumn<T>[];
  data: readonly T[];
  keyExtractor: (row: T, index: number) => string | number;
  isLoading?: boolean;
  isFetching?: boolean;
  loadingRows?: number;
  emptyState?: ReactNode;
  onRowClick?: (row: T) => void;
  stickyFirstColumn?: boolean;
  className?: string;
  tableClassName?: string;
  caption?: string;
}

export function DataTable<T>({
  columns,
  data,
  keyExtractor,
  isLoading = false,
  isFetching = false,
  loadingRows = 5,
  emptyState,
  onRowClick,
  stickyFirstColumn = false,
  className,
  tableClassName,
  caption,
}: DataTableProps<T>) {
  if (!isLoading && data.length === 0 && emptyState) {
    return <>{emptyState}</>;
  }

  const handleRowKeyDown = (event: KeyboardEvent<HTMLTableRowElement>, row: T) => {
    if (!onRowClick) return;
    if (event.key === "Enter" || event.key === " ") {
      // Do not hijack Space/Enter from nested interactive buttons/links inside cells.
      const target = event.target as HTMLElement | null;
      if (target && target !== event.currentTarget && target.closest("a,button,input,select,textarea")) {
        return;
      }
      event.preventDefault();
      onRowClick(row);
    }
  };

  return (
    <div
      className={cn(
        "relative overflow-hidden rounded-2xl border border-white/[0.085] bg-[#1b1d26]",
        className,
      )}
    >
      <div
        className={cn(
          "overflow-x-auto transition-opacity duration-150",
          isFetching && !isLoading && "opacity-65",
        )}
        aria-busy={isLoading || isFetching || undefined}
      >
        <table className={cn("w-full border-collapse text-left text-sm", tableClassName)}>
          {caption && <caption className="sr-only">{caption}</caption>}
          <thead>
            <tr className="border-b border-white/[0.085] bg-[#14151c]/70">
              {columns.map((column, colIdx) => (
                <th
                  key={column.key}
                  scope="col"
                  className={cn(
                    "px-4 py-3.5 text-xs font-semibold uppercase tracking-wider text-[#9ca3af] whitespace-nowrap",
                    stickyFirstColumn &&
                      colIdx === 0 &&
                      "sticky left-0 z-10 bg-[#14151c] shadow-[1px_0_0_rgba(255,255,255,0.06)]",
                    column.headerClassName,
                  )}
                >
                  {column.header}
                </th>
              ))}
            </tr>
          </thead>
          <tbody className="divide-y divide-white/[0.06]">
            {isLoading ? (
              Array.from({ length: loadingRows }).map((_, rowIdx) => (
                <tr key={`skeleton-row-${rowIdx}`}>
                  {columns.map((column, colIdx) => (
                    <td
                      key={`${column.key}-sk-${rowIdx}`}
                      className={cn(
                        "px-4 py-3.5",
                        stickyFirstColumn && colIdx === 0 && "sticky left-0 z-10 bg-[#1b1d26]",
                        column.cellClassName,
                      )}
                    >
                      <Skeleton className="h-4 w-3/4" />
                    </td>
                  ))}
                </tr>
              ))
            ) : data.length === 0 ? (
              <tr>
                <td colSpan={columns.length} className="px-4 py-10 text-center text-sm text-[#9ca3af]">
                  No records to display.
                </td>
              </tr>
            ) : (
              data.map((row, index) => (
                <tr
                  key={keyExtractor(row, index)}
                  tabIndex={onRowClick ? 0 : undefined}
                  onClick={onRowClick ? () => onRowClick(row) : undefined}
                  onKeyDown={onRowClick ? (e) => handleRowKeyDown(e, row) : undefined}
                  className={cn(
                    "transition-colors hover:bg-[#222532]/75",
                    onRowClick &&
                      "cursor-pointer focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-[#d3fb52]",
                  )}
                >
                  {columns.map((column, colIdx) => (
                    <td
                      key={column.key}
                      className={cn(
                        "px-4 py-3.5 text-white/90",
                        stickyFirstColumn &&
                          colIdx === 0 &&
                          "sticky left-0 z-10 bg-[#1b1d26] shadow-[1px_0_0_rgba(255,255,255,0.06)]",
                        column.cellClassName,
                      )}
                    >
                      {column.cell(row, index)}
                    </td>
                  ))}
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
      {/* Subtle right-edge scroll hint on narrow viewports */}
      <div
        aria-hidden="true"
        className="pointer-events-none absolute inset-y-0 right-0 w-6 bg-gradient-to-l from-[#14151c]/70 to-transparent md:hidden"
      />
    </div>
  );
}
