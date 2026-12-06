# Security Policy

*Last updated: 2026-12-06*

## Supported Deployment Topology

- **Backend API & Database:** ASP.NET Core 11 (.NET 11.0.100) + Microsoft SQL Server hosted on MonsterASP.NET IIS.
- **Frontend SPA:** React 19 + Vite 8 + TypeScript hosted on Vercel (`https://teamup-ieee.vercel.app/`).

## Reporting a Vulnerability

Please **do not** open a public GitHub issue for security vulnerabilities. Report vulnerabilities privately via GitHub Security Advisories or directly to the repository maintainers with:

1. Affected endpoint, route, or component.
2. Minimal reproduction steps or proof-of-concept request (redacting real tokens/credentials).
3. Potential impact assessment and suggested remediation, if any.

We aim to acknowledge reports within 48 hours and publish fixes promptly.

## Implemented Baseline Controls

- **Authentication & Sessions:** HS256-pinned JWT access tokens (15m) validated on every request against per-user `SecurityStamp` and active soft-delete state, single-use rotating refresh tokens with reuse detection (RFC 6819 §5.2.2.3), escalating per-account lockout delays, and transparent PBKDF2 password hash upgrades.
- **Authorization (BOLA / RBAC):** Resource-scoped multi-tenant authorization across organizations, committees/units (whole-word HR token matching, locked existing-unit check), events (private event member isolation), projects, and invitations.
- **Transport, Headers & Secrets:** Verified SQL Server TLS (`Encrypt=True;TrustServerCertificate=False`), TLS SMTP (`Email:UseSsl=true`), fail-fast startup secret/entropy validation, strict CSP, HSTS (`max-age=31536000; includeSubDomains`), `Permissions-Policy`, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`.
- **Upload & Export Safety:** Magic-byte validation (JPEG/PNG/WebP ≤ 2 MB), pure-.NET JPEG EXIF/GPS/COM metadata stripping, per-account `StoredImage` upload quotas, CSV formula injection neutralization (`=`, `+`, `-`, `@`, tab/CR/LF + leading whitespace), and tiered rate limiting applied before output caching (`auth-policy`, `directory-policy`, `upload-policy`, `invitations-policy`, `export-policy`, `checkin-policy`).
- **Payload & Integrity Controls:** 512 KB default Kestrel request body limit (`413 Payload Too Large`), `DeleteBehavior.Restrict` everywhere (zero SQL cascades), and immutable `AuditLog` + `ScoreTransaction` ledgers.
