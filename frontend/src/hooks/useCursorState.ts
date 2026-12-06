/**
 * @date 2026-12-06
 * @purpose Reusable React state hook for keyset (cursor-based) pagination with zero SQL OFFSET drift and clean filter-reset semantics.
 */
import { useCallback, useState } from "react";
import type { CursorDirection } from "@/api";

export interface CursorPaginationState {
  page: number;
  cursor?: string;
  direction?: CursorDirection;
}

export function useCursorState(initialPage = 1) {
  const [state, setState] = useState<CursorPaginationState>({
    page: Math.max(1, initialPage),
  });

  const goNext = useCallback((nextCursor: string) => {
    setState((prev) => ({
      page: prev.page + 1,
      cursor: nextCursor,
      direction: "next",
    }));
  }, []);

  const goPrevious = useCallback((previousCursor: string) => {
    setState((prev) => {
      if (prev.page <= 2) {
        return { page: 1 };
      }
      return {
        page: prev.page - 1,
        cursor: previousCursor,
        direction: "prev",
      };
    });
  }, []);

  const reset = useCallback(() => {
    setState({ page: 1 });
  }, []);

  return {
    page: state.page,
    cursor: state.cursor,
    direction: state.direction,
    goNext,
    goPrevious,
    reset,
    queryArgs: state.cursor
      ? { page: state.page, cursor: state.cursor, direction: state.direction }
      : { page: state.page },
  };
}
