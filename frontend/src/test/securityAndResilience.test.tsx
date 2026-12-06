/**
 * @date 2026-12-06
 * @purpose Regression unit tests covering client.ts single-flight refresh mutex, 5xx token preservation, HTML proxy error stripping, correlation IDs, redirect guards, ErrorBoundary, and CursorPagination.
 */
import { fireEvent, render, screen } from "@testing-library/react";
import { AxiosError, AxiosHeaders, type AxiosAdapter, type InternalAxiosRequestConfig } from "axios";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ApiClientError, createApiClient } from "@/api/client";
import { CursorPagination } from "@/components/ui/CursorPagination";
import { ErrorBoundary } from "@/components/ui/ErrorBoundary";
import { tokenStorage } from "@/lib/tokenStorage";
import { isSafeHttpUrl, isSafeInternalRedirect } from "@/lib/urlValidation";

function makeAxiosError(
  status: number,
  data: unknown,
  config: InternalAxiosRequestConfig,
  headers: Record<string, string> = {},
): AxiosError {
  return new AxiosError(
    `Request failed with status ${status}`,
    status === 0 ? "ERR_NETWORK" : "ERR_BAD_RESPONSE",
    config,
    undefined,
    status === 0
      ? undefined
      : {
          status,
          statusText: String(status),
          headers: AxiosHeaders.from(headers),
          config,
          data,
        },
  );
}

describe("API client resilience & security", () => {
  beforeEach(() => {
    window.localStorage.clear();
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("coalesces concurrent 401s into a single refresh request and replays both calls", async () => {
    tokenStorage.setTokens("expired-access", "refresh-1");
    let refreshCalls = 0;

    const adapter: AxiosAdapter = async (config) => {
      if (config.url?.includes("/auth/refresh")) {
        refreshCalls += 1;
        await new Promise((r) => setTimeout(r, 15));
        return {
          status: 200,
          statusText: "OK",
          headers: AxiosHeaders.from({}),
          config,
          data: {
            success: true,
            message: "OK",
            statusCode: 200,
            data: { accessToken: "fresh-access", refreshToken: "refresh-2" },
            timestamp: new Date().toISOString(),
          },
        };
      }

      const authHeader = AxiosHeaders.from(config.headers).get("Authorization");
      if (authHeader === "Bearer expired-access") {
        throw makeAxiosError(401, { message: "Expired" }, config);
      }

      return {
        status: 200,
        statusText: "OK",
        headers: AxiosHeaders.from({}),
        config,
        data: { success: true, message: "OK", statusCode: 200, data: { ok: true }, timestamp: "" },
      };
    };

    const client = createApiClient({ baseURL: "https://api.example.test" });
    client.defaults.adapter = adapter;

    const [r1, r2] = await Promise.all([client.get("/api/v1/a"), client.get("/api/v1/b")]);
    expect(refreshCalls).toBe(1);
    expect(r1.status).toBe(200);
    expect(r2.status).toBe(200);
    expect(tokenStorage.getAccessToken()).toBe("fresh-access");
    expect(tokenStorage.getRefreshToken()).toBe("refresh-2");
  });

  it("preserves stored tokens when refresh fails with transient 503 outage", async () => {
    tokenStorage.setTokens("expired-access", "refresh-keep");
    const onExpired = vi.fn();

    const adapter: AxiosAdapter = async (config) => {
      if (config.url?.includes("/auth/refresh")) {
        throw makeAxiosError(503, "<html><body>503 Service Unavailable</body></html>", config, {
          "x-correlation-id": "corr-503-abc",
        });
      }
      throw makeAxiosError(401, { message: "Unauthorized" }, config);
    };

    const client = createApiClient({
      baseURL: "https://api.example.test",
      onSessionExpired: onExpired,
    });
    client.defaults.adapter = adapter;

    await expect(client.get("/api/v1/protected")).rejects.toSatisfy((err: unknown) => {
      expect(err).toBeInstanceOf(ApiClientError);
      const apiErr = err as ApiClientError;
      expect(apiErr.statusCode).toBe(503);
      expect(apiErr.message).not.toContain("<html>");
      expect(apiErr.correlationId).toBe("corr-503-abc");
      return true;
    });

    expect(onExpired).not.toHaveBeenCalled();
    expect(tokenStorage.getRefreshToken()).toBe("refresh-keep");
  });

  it("clears tokens and emits sessionExpired when refresh explicitly returns 401", async () => {
    tokenStorage.setTokens("expired-access", "refresh-revoked");
    const onExpired = vi.fn();

    const adapter: AxiosAdapter = async (config) => {
      if (config.url?.includes("/auth/refresh")) {
        throw makeAxiosError(401, { message: "Revoked token" }, config);
      }
      throw makeAxiosError(401, { message: "Expired" }, config);
    };

    const client = createApiClient({
      baseURL: "https://api.example.test",
      onSessionExpired: onExpired,
    });
    client.defaults.adapter = adapter;

    await expect(client.get("/api/v1/protected")).rejects.toBeInstanceOf(ApiClientError);
    expect(onExpired).toHaveBeenCalledTimes(1);
    expect(tokenStorage.getRefreshToken()).toBeNull();
  });
});

describe("URL & redirect validation", () => {
  it("blocks open redirects, backslashes, userinfo, and private RFC1918 hosts", () => {
    expect(isSafeInternalRedirect("/projects/12?tab=tasks")).toBe(true);
    expect(isSafeInternalRedirect("//evil.com")).toBe(false);
    expect(isSafeInternalRedirect("/\\evil.com")).toBe(false);
    expect(isSafeInternalRedirect("https://evil.com")).toBe(false);
    expect(isSafeInternalRedirect("/auth/login")).toBe(false);

    expect(isSafeHttpUrl("https://github.com/teamup")).toBe(true);
    expect(isSafeHttpUrl("https://user:pass@github.com")).toBe(false);
    expect(isSafeHttpUrl("http://192.168.1.1/admin")).toBe(false);
    expect(isSafeHttpUrl("http://169.254.169.254/latest/meta-data")).toBe(false);
    expect(isSafeHttpUrl("http://10.0.0.5/")).toBe(false);
    expect(isSafeHttpUrl("http://172.16.0.1/")).toBe(false);
  });
});

describe("ErrorBoundary & CursorPagination", () => {
  it("isolates route render errors and allows retry without unmounting parent chrome", () => {
    const consoleSpy = vi.spyOn(console, "error").mockImplementation(() => undefined);
    let shouldThrow = true;
    function FlakyView() {
      if (shouldThrow) throw new Error("Boom render failure");
      return <p>Recovered content</p>;
    }

    render(
      <div>
        <nav>Persistent Navbar</nav>
        <ErrorBoundary variant="route" resetKey="/projects">
          <FlakyView />
        </ErrorBoundary>
      </div>,
    );

    expect(screen.getByText("Persistent Navbar")).toBeInTheDocument();
    expect(screen.getByRole("alert")).toHaveTextContent(/Something went wrong/i);

    shouldThrow = false;
    fireEvent.click(screen.getByRole("button", { name: /Try again/i }));
    expect(screen.getByText("Recovered content")).toBeInTheDocument();
    consoleSpy.mockRestore();
  });

  it("emits opaque cursors on Next/Previous without offset page jumps", () => {
    const onNext = vi.fn();
    const onPrevious = vi.fn();
    const onFirst = vi.fn();

    render(
      <CursorPagination
        page={2}
        pageSize={20}
        itemCount={20}
        totalCount={55}
        hasNextPage
        hasPreviousPage
        nextCursor="cur-next-2"
        previousCursor="cur-prev-2"
        onNext={onNext}
        onPrevious={onPrevious}
        onFirst={onFirst}
      />,
    );

    expect(screen.getByText(/21/)).toBeInTheDocument();
    expect(screen.getByText(/40/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /Next page/i }));
    expect(onNext).toHaveBeenCalledWith("cur-next-2");
    fireEvent.click(screen.getByRole("button", { name: /Previous page/i }));
    expect(onPrevious).toHaveBeenCalledWith("cur-prev-2");
    fireEvent.click(screen.getByRole("button", { name: /First page/i }));
    expect(onFirst).toHaveBeenCalledTimes(1);
  });
});
