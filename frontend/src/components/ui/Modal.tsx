/**
 * @date 2026-12-06
 * @purpose Accessible Modal dialog with focus trap, focus restoration, Escape/backdrop dismissal, loading close-lock, and unsaved-changes guard.
 */
import { X } from "lucide-react";
import {
  useCallback,
  useEffect,
  useId,
  useRef,
  useState,
  type MouseEvent,
  type ReactNode,
} from "react";
import { createPortal } from "react-dom";
import { cn } from "@/lib/cn";

export type ModalSize = "sm" | "md" | "lg" | "xl";

export interface ModalProps {
  open: boolean;
  onClose: () => void;
  title?: string;
  description?: string;
  size?: ModalSize;
  footer?: ReactNode;
  children: ReactNode;
  closeOnBackdropClick?: boolean;
  /** Blocks Escape, backdrop, and close-button dismissal (e.g. while an in-flight destructive mutation runs). */
  preventClose?: boolean;
  /** Prompts with an inline discard banner before dismissing via backdrop/Escape/close button when unsaved edits exist. */
  isDirty?: boolean;
  className?: string;
}

const SIZE_CLASSES: Record<ModalSize, string> = {
  sm: "max-w-md",
  md: "max-w-lg",
  lg: "max-w-2xl",
  xl: "max-w-4xl",
};

const FOCUSABLE_SELECTOR = [
  'a[href]:not([tabindex="-1"])',
  'button:not([disabled]):not([tabindex="-1"])',
  'textarea:not([disabled]):not([tabindex="-1"])',
  'input:not([disabled]):not([type="hidden"]):not([tabindex="-1"])',
  'select:not([disabled]):not([tabindex="-1"])',
  '[tabindex]:not([tabindex="-1"])',
].join(",");

export function Modal({
  open,
  onClose,
  title,
  description,
  size = "md",
  footer,
  children,
  closeOnBackdropClick = true,
  preventClose = false,
  isDirty = false,
  className,
}: ModalProps) {
  const titleId = useId();
  const descriptionId = useId();
  const dialogRef = useRef<HTMLDivElement>(null);
  const previousFocusRef = useRef<HTMLElement | null>(null);
  const [confirmingDiscard, setConfirmingDiscard] = useState(false);

  const requestClose = useCallback(() => {
    if (preventClose) {
      return;
    }
    if (isDirty && !confirmingDiscard) {
      setConfirmingDiscard(true);
      return;
    }
    setConfirmingDiscard(false);
    onClose();
  }, [preventClose, isDirty, confirmingDiscard, onClose]);

  useEffect(() => {
    if (!open) {
      setConfirmingDiscard(false);
      return;
    }

    previousFocusRef.current =
      document.activeElement instanceof HTMLElement ? document.activeElement : null;

    const focusTimer = window.requestAnimationFrame(() => {
      const dialog = dialogRef.current;
      if (!dialog) {
        return;
      }
      if (dialog.contains(document.activeElement)) {
        return;
      }
      const focusables = dialog.querySelectorAll<HTMLElement>(FOCUSABLE_SELECTOR);
      const firstInput = Array.from(focusables).find(
        (el) => el.getAttribute("aria-label") !== "Close modal",
      );
      (firstInput ?? focusables[0] ?? dialog).focus();
    });

    const previousOverflow = document.body.style.overflow;
    document.body.style.overflow = "hidden";

    return () => {
      window.cancelAnimationFrame(focusTimer);
      document.body.style.overflow = previousOverflow;
      const previous = previousFocusRef.current;
      if (previous && document.contains(previous)) {
        previous.focus();
      }
    };
  }, [open]);

  useEffect(() => {
    if (!open) {
      return;
    }

    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape") {
        event.stopPropagation();
        requestClose();
        return;
      }

      if (event.key === "Tab" && dialogRef.current) {
        const focusables = Array.from(
          dialogRef.current.querySelectorAll<HTMLElement>(FOCUSABLE_SELECTOR),
        ).filter((el) => el.offsetParent !== null || el === document.activeElement);

        if (focusables.length === 0) {
          event.preventDefault();
          dialogRef.current.focus();
          return;
        }

        const first = focusables[0];
        const last = focusables[focusables.length - 1];
        if (!first || !last) {
          return;
        }

        if (event.shiftKey && (document.activeElement === first || document.activeElement === dialogRef.current)) {
          event.preventDefault();
          last.focus();
        } else if (!event.shiftKey && document.activeElement === last) {
          event.preventDefault();
          first.focus();
        }
      }
    };

    window.addEventListener("keydown", handleKeyDown);
    return () => {
      window.removeEventListener("keydown", handleKeyDown);
    };
  }, [open, requestClose]);

  useEffect(() => {
    if (!isDirty && confirmingDiscard) {
      setConfirmingDiscard(false);
    }
  }, [isDirty, confirmingDiscard]);

  if (!open) {
    return null;
  }

  const handleBackdropClick = (event: MouseEvent<HTMLDivElement>) => {
    if (closeOnBackdropClick && event.target === event.currentTarget) {
      requestClose();
    }
  };

  const content = (
    <div
      role="presentation"
      onClick={handleBackdropClick}
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-3 backdrop-blur-sm sm:p-4"
    >
      <div
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        tabIndex={-1}
        aria-labelledby={title ? titleId : undefined}
        aria-describedby={description ? descriptionId : undefined}
        className={cn(
          "relative flex max-h-[90dvh] w-full flex-col overflow-hidden rounded-2xl border border-white/12 bg-[#1b1d26] text-white shadow-2xl shadow-black/70 focus:outline-none",
          SIZE_CLASSES[size],
          className,
        )}
      >
        {(title || description) && (
          <div className="flex items-start justify-between gap-4 border-b border-white/[0.085] px-4 py-4 sm:px-6 sm:py-5">
            <div className="min-w-0 space-y-1">
              {title && (
                <h2
                  id={titleId}
                  className="text-lg font-semibold tracking-tight text-white"
                  style={{ fontFamily: "var(--font-heading)" }}
                >
                  {title}
                </h2>
              )}
              {description && (
                <p id={descriptionId} className="text-sm text-[#9ca3af]">
                  {description}
                </p>
              )}
            </div>

            <button
              type="button"
              disabled={preventClose}
              onClick={requestClose}
              aria-label="Close modal"
              className="inline-flex min-h-[44px] min-w-[44px] shrink-0 cursor-pointer items-center justify-center rounded-lg text-white/60 transition-colors hover:bg-white/10 hover:text-white focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52] disabled:cursor-not-allowed disabled:opacity-40 sm:min-h-[36px] sm:min-w-[36px]"
            >
              <X className="size-4" aria-hidden="true" />
            </button>
          </div>
        )}

        {confirmingDiscard && (
          <div
            role="alert"
            className="flex flex-wrap items-center justify-between gap-3 border-b border-amber-400/30 bg-amber-500/12 px-4 py-2.5 text-xs text-amber-200 sm:px-6"
          >
            <span className="font-medium">You have unsaved changes. Discard them and close?</span>
            <div className="flex items-center gap-2">
              <button
                type="button"
                onClick={() => setConfirmingDiscard(false)}
                className="cursor-pointer rounded-lg border border-white/15 bg-white/5 px-2.5 py-1 font-semibold text-white hover:bg-white/10"
              >
                Keep editing
              </button>
              <button
                type="button"
                onClick={() => {
                  setConfirmingDiscard(false);
                  onClose();
                }}
                className="cursor-pointer rounded-lg bg-amber-400 px-2.5 py-1 font-bold text-[#14151c] hover:bg-amber-300"
              >
                Discard
              </button>
            </div>
          </div>
        )}

        <div className="flex-1 overflow-y-auto px-4 py-4 sm:px-6 sm:py-5">{children}</div>

        {footer && (
          <div className="flex flex-wrap items-center justify-end gap-2.5 border-t border-white/[0.085] bg-[#14151c]/50 px-4 py-3.5 sm:px-6 sm:py-4">
            {footer}
          </div>
        )}
      </div>
    </div>
  );

  return typeof document !== "undefined" ? createPortal(content, document.body) : content;
}
