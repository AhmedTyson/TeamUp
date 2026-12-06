/**
 * @date 2026-11-21
 * @purpose Root authentication context providing JWT claim hints (sub, role, org_admin[]), session hydration, and live refresh/expiry sync.
 */
import { useQueryClient } from "@tanstack/react-query";
import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from "react";
import { useLocation, useNavigate } from "react-router-dom";
import {
  ApiClientError,
  authApi,
  authClientEvents,
  USER_ROLES,
  type AuthResult,
  type AuthStudentSummary,
  type LoginPayload,
  type RegisterPayload,
} from "@/api";
import { env } from "@/lib/env";
import { decodeJwtPayload, type DecodedJwtClaims } from "@/lib/jwt";
import { queryKeys } from "@/lib/queryKeys";
import { tokenStorage } from "@/lib/tokenStorage";

export interface AuthContextValue {
  user: AuthStudentSummary | null;
  claims: DecodedJwtClaims | null;
  isAuthenticated: boolean;
  isLoading: boolean;
  isPlatformAdmin: boolean;
  isOrgAdmin: boolean;
  orgAdminIds: readonly number[];
  isOrgAdminOf: (organizationId: number) => boolean;
  login: (payload: LoginPayload) => Promise<AuthResult>;
  register: (payload: RegisterPayload) => Promise<AuthResult>;
  logout: () => Promise<void>;
  refreshSession: () => Promise<void>;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export interface AuthProviderProps {
  children: ReactNode;
  /** Optional initial user override useful in component unit tests. */
  initialUser?: AuthStudentSummary | null;
}

export function AuthProvider({ children, initialUser }: AuthProviderProps) {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const location = useLocation();
  const locationRef = useRef(location);
  useEffect(() => {
    locationRef.current = location;
  }, [location]);

  const hasInitialUserOverride = initialUser !== undefined;
  const [user, setUser] = useState<AuthStudentSummary | null>(initialUser ?? null);
  const [claims, setClaims] = useState<DecodedJwtClaims | null>(() =>
    decodeJwtPayload(tokenStorage.getAccessToken()),
  );
  const [isLoading, setIsLoading] = useState<boolean>(() => {
    if (hasInitialUserOverride) {
      return false;
    }
    return Boolean(tokenStorage.getAccessToken() || tokenStorage.getRefreshToken());
  });

  const applyAuthResult = useCallback(
    (result: AuthResult) => {
      tokenStorage.setTokens(result.accessToken, result.refreshToken);
      setClaims(decodeJwtPayload(result.accessToken));
      setUser(result.student);
      queryClient.removeQueries({ queryKey: queryKeys.auth.me });
    },
    [queryClient],
  );

  const clearLocalSession = useCallback(() => {
    tokenStorage.clear();
    // Purge per-student cached event passes and organization application badges on sign-out.
    try {
      const storage = typeof window !== "undefined" ? window.localStorage : null;
      if (storage) {
        const keysToRemove: string[] = [];
        for (let i = 0; i < storage.length; i += 1) {
          const key = storage.key(i);
          if (key && (key.startsWith("teamup.eventReg.") || key.startsWith("teamup.orgApp."))) {
            keysToRemove.push(key);
          }
        }
        for (const key of keysToRemove) {
          storage.removeItem(key);
        }
      }
    } catch {
      // Ignore storage access failures in restricted browser modes.
    }
    setUser(null);
    setClaims(null);
    queryClient.clear();
  }, [queryClient]);

  const isTransientServerOrNetworkError = (err: unknown): boolean =>
    err instanceof ApiClientError && (err.statusCode === 0 || err.statusCode === 429 || err.statusCode >= 500);

  const refreshSession = useCallback(async () => {
    const accessToken = tokenStorage.getAccessToken();
    const refreshToken = tokenStorage.getRefreshToken();

    if (!accessToken && !refreshToken) {
      setUser(null);
      setClaims(null);
      setIsLoading(false);
      return;
    }

    // Avoid blanking out mounted protected routes when revalidating an already-loaded user in the background.
    setIsLoading((prev) => (user === null ? true : prev));
    try {
      const student = await authApi.getCurrentStudent();
      const latestAccessToken = tokenStorage.getAccessToken();
      setClaims(decodeJwtPayload(latestAccessToken));
      setUser(student);
      queryClient.setQueryData(queryKeys.auth.me, student);
    } catch (err: unknown) {
      if (!isTransientServerOrNetworkError(err)) {
        clearLocalSession();
      }
    } finally {
      setIsLoading(false);
    }
  }, [clearLocalSession, queryClient, user]);

  // Hydrate authenticated session on initial mount if stored tokens exist
  useEffect(() => {
    if (hasInitialUserOverride) {
      return;
    }

    const accessToken = tokenStorage.getAccessToken();
    const refreshToken = tokenStorage.getRefreshToken();
    if (!accessToken && !refreshToken) {
      setIsLoading(false);
      return;
    }

    const controller = new AbortController();
    let active = true;

    authApi
      .getCurrentStudent(controller.signal)
      .then((student) => {
        if (!active) {
          return;
        }
        setClaims(decodeJwtPayload(tokenStorage.getAccessToken()));
        setUser(student);
        queryClient.setQueryData(queryKeys.auth.me, student);
      })
      .catch((err: unknown) => {
        if (!active || controller.signal.aborted) {
          return;
        }
        // Keep stored tokens if the backend is waking from IIS cold start or temporarily unreachable.
        if (!isTransientServerOrNetworkError(err)) {
          clearLocalSession();
        }
      })
      .finally(() => {
        if (active) {
          setIsLoading(false);
        }
      });

    return () => {
      active = false;
      controller.abort();
    };
  }, [clearLocalSession, hasInitialUserOverride, queryClient]);

  // Proactively wake the backend & silently refresh near-expiry JWTs when returning to an idle browser tab.
  useEffect(() => {
    if (hasInitialUserOverride || import.meta.env.VITEST) {
      return;
    }

    let hiddenSince: number | null = null;
    const handleVisibilityChange = () => {
      if (document.visibilityState === "hidden") {
        hiddenSince = Date.now();
        return;
      }
      if (document.visibilityState !== "visible") {
        return;
      }

      const idleMs = hiddenSince !== null ? Date.now() - hiddenSince : 0;
      hiddenSince = null;

      // After 8+ minutes idle, send a lightweight zero-DB /health/live ping to wake sleeping IIS workers immediately.
      if (idleMs >= 8 * 60_000 && typeof fetch === "function") {
        const base = env.apiBaseUrl.trim().replace(/\/+$/, "");
        void fetch(`${base}/health/live`, { method: "GET", cache: "no-store" }).catch(() => undefined);
      }

      const accessToken = tokenStorage.getAccessToken();
      const refreshToken = tokenStorage.getRefreshToken();
      if (!refreshToken) {
        return;
      }

      const decoded = decodeJwtPayload(accessToken);
      const nowSeconds = Math.floor(Date.now() / 1000);
      const expiresSoon = !decoded?.exp || decoded.exp - nowSeconds <= 90;

      if (expiresSoon || idleMs >= 10 * 60_000) {
        void authApi
          .getCurrentStudent()
          .then((student) => {
            setClaims(decodeJwtPayload(tokenStorage.getAccessToken()));
            setUser(student);
            queryClient.setQueryData(queryKeys.auth.me, student);
          })
          .catch(() => undefined);
      }
    };

    document.addEventListener("visibilitychange", handleVisibilityChange);
    return () => {
      document.removeEventListener("visibilitychange", handleVisibilityChange);
    };
  }, [hasInitialUserOverride, queryClient]);

  // Keep decoded JWT claims & redirect behavior synced with Axios silent refresh events and sibling browser tabs.
  useEffect(() => {
    const unsubRefresh = authClientEvents.onTokensRefreshed((newAccessToken) => {
      setClaims(decodeJwtPayload(newAccessToken));
    });

    const unsubExpired = authClientEvents.onSessionExpired(() => {
      clearLocalSession();
      const current = locationRef.current;
      if (!current.pathname.startsWith("/auth/")) {
        void navigate("/auth/login?reason=session_expired", {
          replace: true,
          state: { from: current },
        });
      }
    });

    const handleStorage = (event: StorageEvent) => {
      if (event.key === "teamup.accessToken") {
        if (!event.newValue) {
          setUser(null);
          setClaims(null);
          queryClient.clear();
          const current = locationRef.current;
          if (!current.pathname.startsWith("/auth/")) {
            void navigate("/auth/login", { replace: true });
          }
        } else {
          setClaims(decodeJwtPayload(event.newValue));
        }
      } else if (event.key === null) {
        setUser(null);
        setClaims(null);
        queryClient.clear();
      }
    };

    window.addEventListener("storage", handleStorage);
    return () => {
      unsubRefresh();
      unsubExpired();
      window.removeEventListener("storage", handleStorage);
    };
  }, [clearLocalSession, navigate, queryClient]);

  const login = useCallback(
    async (payload: LoginPayload): Promise<AuthResult> => {
      const result = await authApi.login(payload);
      applyAuthResult(result);
      return result;
    },
    [applyAuthResult],
  );

  const register = useCallback(
    async (payload: RegisterPayload): Promise<AuthResult> => {
      const result = await authApi.register(payload);
      applyAuthResult(result);
      return result;
    },
    [applyAuthResult],
  );

  const logout = useCallback(async (): Promise<void> => {
    try {
      if (tokenStorage.getAccessToken()) {
        await authApi.logout();
      }
    } catch {
      // Best-effort server logout; always clear local session even if token already expired.
    } finally {
      clearLocalSession();
    }
  }, [clearLocalSession]);

  const effectiveRole = user?.role ?? claims?.role ?? null;
  const isPlatformAdmin = effectiveRole === USER_ROLES.PlatformAdmin;
  const isOrgAdmin = effectiveRole === USER_ROLES.OrgAdmin || isPlatformAdmin;
  const orgAdminIds = useMemo(() => claims?.orgAdminIds ?? [], [claims]);

  const isOrgAdminOf = useCallback(
    (organizationId: number): boolean => {
      if (isPlatformAdmin) {
        return true;
      }
      return orgAdminIds.includes(organizationId);
    },
    [isPlatformAdmin, orgAdminIds],
  );

  const value = useMemo<AuthContextValue>(
    () => ({
      user,
      claims,
      isAuthenticated: Boolean(user),
      isLoading,
      isPlatformAdmin,
      isOrgAdmin,
      orgAdminIds,
      isOrgAdminOf,
      login,
      register,
      logout,
      refreshSession,
    }),
    [
      user,
      claims,
      isLoading,
      isPlatformAdmin,
      isOrgAdmin,
      orgAdminIds,
      isOrgAdminOf,
      login,
      register,
      logout,
      refreshSession,
    ],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) {
    throw new Error("useAuth() must be used within an <AuthProvider />.");
  }
  return ctx;
}
