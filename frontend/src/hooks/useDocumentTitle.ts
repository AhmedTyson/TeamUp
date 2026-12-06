/**
 * @date 2026-12-06
 * @purpose Lightweight dynamic document.title hook for browser tabs, history, and screen readers (PDF-16).
 */
import { useEffect } from "react";

const DEFAULT_TITLE = "TeamUp · Student Collaboration Network";

export function useDocumentTitle(title?: string | null) {
  useEffect(() => {
    const trimmed = title?.trim();
    document.title = trimmed ? `${trimmed} · TeamUp` : DEFAULT_TITLE;
    return () => {
      document.title = DEFAULT_TITLE;
    };
  }, [title]);
}
