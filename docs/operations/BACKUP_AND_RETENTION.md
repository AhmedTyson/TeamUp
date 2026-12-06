# Backup, Restore & Retention Runbook

*Date: 2026-12-06 — MonsterASP.NET SQL Server + Vercel Topology*

## 1. Database Backups (MonsterASP.NET SQL Server)

- **Automated daily backups:** Enable/verify scheduled `.bak` exports in the MonsterASP.NET control panel targeting off-host storage.
- **Pre-deployment snapshot:** Before applying a schema migration (`AddKeysetIndexesAndTotalPoints` or newer), trigger a manual SQL Server backup via the control panel or generate a `.bacpac` archive using `sqlpackage`.
- **Idempotent migration script:** Every release keeps an up-to-date, zero-cascade SQL script at `docs/database/teamup-sqlserver-idempotent.sql`:
  ```pwsh
  dotnet ef migrations script --idempotent --project backend/src/TeamUp.Infrastructure --startup-project backend/src/TeamUp.Api --output docs/database/teamup-sqlserver-idempotent.sql
  ```
- **Production `AutoMigrate` note:** `.github/workflows/deploy-monsterasp.yml` deploys via WebDeploy and relies on `Database:AutoMigrate=true` for single-instance IIS startups (which now emits a structured warning log). For multi-instance scaling, apply `teamup-sqlserver-idempotent.sql` in CI and set `Database:BlockProductionAutoMigrate=true`.

## 2. Restore Drill Procedure (Quarterly)

1. Download the latest `.bak` / `.bacpac` backup.
2. Restore into a separate staging database (never overwrite production directly).
3. Verify row counts for `Student`, `Organization`, `Project`, `Event`, `ScoreTransaction`, `AuditLog`, and `StoredImage`.
4. Reconcile `Student.TotalPoints` against `ScoreTransaction` sums:
   ```sql
   SELECT COUNT(*) AS DriftCount
   FROM [Student] s
   CROSS APPLY (
     SELECT COALESCE(SUM(CAST(t.[Points] AS bigint)), 0) AS SumPoints
     FROM [ScoreTransaction] t
     WHERE t.[StudentId] = s.[StudentId]
   ) calc
   WHERE s.[TotalPoints] <> calc.SumPoints;
   ```
5. Record restore duration (RTO target: ≤ 30 min) and backup lag (RPO target: ≤ 24 h).

## 3. Data Retention & Soft-Delete Policy

| Table / Asset | Retention Window | Pruning Strategy |
| --- | --- | --- |
| `AuditLog` | 365 days online | Export older ranges via `GET /api/v1/admin/audit-logs/export.csv` to cold archive before purging. |
| `ScoreTransaction` | Permanent | Append-only XP ledger backing `Student.TotalPoints`. |
| `Notification` (read) | 90 days | Periodic batch delete of read notifications older than 90 days. |
| Soft-deleted entities (`DeletedAt IS NOT NULL`) | 90 days recovery window | Recoverable via Admin Console (`/admin/restore`); purge only after explicit review. |
| `StoredImage` | Bound by user quota (20 images / 25 MB per student) | Orphan cleanup script may remove unreferenced non-seed rows (`UploadedByStudentId IS NOT NULL`). |
| `Student.RefreshToken` / reset tokens | Auto-expiring (7d / 15m) | Cleared on logout, password reset, role change, or admin demotion. |
