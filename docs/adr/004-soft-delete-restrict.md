# ADR 004: Soft-Delete Recovery & Strict `DeleteBehavior.Restrict`

- **Date:** 2026-12-06
- **Status:** Accepted

## Context
SQL Server rejects multiple cascade delete paths across interconnected tables (`Student`, `Organization`, `Project`, `Event`), and accidental deletions in a student ecosystem require admin recovery without losing audit/XP history.

## Decision
Apply global EF Core soft-delete query filters (`DeletedAt IS NULL`) across 8 recoverable entities (`Student`, `University`, `Faculty`, `Skill`, `Project`, `Organization`, `Event`, `Badge`), wrap explicit soft-delete visibility in `IncludeSoftDeleted<T>()`, and enforce `DeleteBehavior.Restrict` across all foreign keys.

## Consequences
- CI verifies zero `ON DELETE CASCADE` or `ON DELETE SET NULL` lines in `docs/database/teamup-sqlserver-idempotent.sql`.
- Filtered unique indexes (`WHERE [DeletedAt] IS NULL`) allow re-creating records after soft-delete while maintaining uniqueness for active rows.
- Every restore action in `/admin/restore` evicts relevant output caches and writes an immutable `AuditLog` entry.
