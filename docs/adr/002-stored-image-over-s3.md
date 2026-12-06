# ADR 002: SQL Server `StoredImage` Table Over External AWS S3

- **Date:** 2026-12-06
- **Status:** Accepted

## Context
Student profile avatars, organization covers, and event covers originally mixed `wwwroot/images/people` disk writes (wiped during clean WebDeploy releases on MonsterASP.NET) with database-backed `StoredImage` rows. External reviewers suggested migrating media to AWS S3 / Cloudflare R2.

## Decision
Reject external S3 object storage vendor lock-in and credential overhead. Route **all** user uploads (including profile photos via `LocalProfilePhotoStorage` → `IImageService`) through the existing SQL Server `StoredImage` table served at `/api/v1/images/{guid}`, hardened with:
- Magic-byte JPEG/PNG/WebP validation (≤ 2 MB).
- Pure-.NET JPEG APP1 (EXIF/GPS/XMP) and COM metadata stripping.
- Per-account quotas (20 images / 25 MB for students).
- Immutable strong `ETag` + `If-None-Match` (`304 Not Modified`) + `Cache-Control: public, max-age=31536000, immutable`.

## Consequences
- Zero external cloud billing or IAM key management; single backup/restore unit inside SQL Server.
- User portraits survive every MonsterASP.NET WebDeploy redeploy cleanly.
- Seeded static images under `wwwroot/images/*` remain fast local static files.
