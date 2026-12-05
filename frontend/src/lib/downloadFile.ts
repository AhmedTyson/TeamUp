/**
 * @date 2026-12-06
 * @purpose Shared browser download helpers with deferred revokeObjectURL and RFC 5987 Content-Disposition filename decoding.
 */

export function parseContentDispositionFileName(
  dispositionHeader: string | null | undefined,
  fallback: string,
): string {
  if (!dispositionHeader) {
    return fallback;
  }

  // Prefer RFC 5987 extended filename*=UTF-8''...
  const extMatch = dispositionHeader.match(/filename\*\s*=\s*(?:UTF-8''|utf-8'')([^;\r\n]+)/i);
  if (extMatch?.[1]) {
    try {
      const decoded = decodeURIComponent(extMatch[1].trim().replace(/^["']|["']$/g, ""));
      if (decoded) {
        return decoded;
      }
    } catch {
      // Fall through to legacy filename parameter
    }
  }

  const basicMatch = dispositionHeader.match(/filename\s*=\s*["']?([^"';\r\n]+)["']?/i);
  const basicName = basicMatch?.[1]?.trim();
  return basicName || fallback;
}

export function triggerBlobDownload(blob: Blob, filename: string): void {
  if (typeof URL.createObjectURL !== "function") {
    return;
  }
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = filename;
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  if (typeof URL.revokeObjectURL === "function") {
    window.setTimeout(() => URL.revokeObjectURL(url), 1000);
  }
}

export function triggerFileDownload(
  content: string,
  filename: string,
  mimeType = "text/plain;charset=utf-8",
): void {
  const blob = new Blob([content], { type: mimeType });
  triggerBlobDownload(blob, filename);
}
