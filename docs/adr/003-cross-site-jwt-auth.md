# ADR 003: Cross-Site JWT Bearer + Hardened Refresh Token Lifecycle

- **Date:** 2026-12-06
- **Status:** Accepted

## Context
TeamUp's frontend runs on `https://teamup-ieee.vercel.app` while the API runs on `https://teamup-api.runasp.net` (cross-site origins). Modern browsers (Safari ITP, Brave, Firefox ETP) partition or block third-party `SameSite=None` cookies by default.

## Decision
Retain short-lived HS256-pinned JWT access tokens (15m) + single-use rotating refresh tokens in the current cross-site topology, hardened with:
1. Strict CSP (`script-src 'self'`, `object-src 'none'`, `frame-ancestors 'none'`) eliminating inline script XSS vectors.
2. Server-side per-user `SecurityStamp` validation on every request and RFC 6819 refresh-reuse revocation.
3. Single-flight client refresh mutex wrapped in `navigator.locks` (cross-tab) plus `storage` event sync across tabs.
4. Token preservation during transient `5xx`/offline blips (clear only on explicit `401`/`403`).

## Future Evolution
If both frontend and API move behind a single custom domain (e.g., Vercel rewrite proxy `/api/*` → backend), migrating refresh tokens to `HttpOnly; Secure; SameSite=Lax` cookies becomes straightforward without breaking Safari users.
