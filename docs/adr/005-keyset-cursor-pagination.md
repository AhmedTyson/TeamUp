# ADR 005: Opaque Keyset (Cursor-Based) Pagination & Materialized `Student.TotalPoints`

- **Date:** 2026-12-06
- **Status:** Accepted

## Context
SQL `OFFSET`/`FETCH` scans and discards all preceding rows on deep pages and exhibits duplicate/skipped items when rows are inserted or deleted concurrently. Additionally, ranking leaderboards by grouping the entire `ScoreTransaction` table in RAM risks OOM on 256 MB IIS pools.

## Decision
1. Implement stateless URL-safe Base64 `v1` composite cursors (`KeysetCursorCodec`) using `Take(pageSize + 1)` forward/backward seek predicates across all high-churn feeds, ledgers, and directories, backed by 23 composite filtered indexes.
2. Keep `nextCursor`, `previousCursor`, `hasNextPage`, and `hasPreviousPage` directly on `PagedResult<T>` alongside `page`/`totalCount` for zero-downtime rolling deploys between Vercel and MonsterASP.NET.
3. Navigate interactively in the React SPA exclusively through `<CursorPagination>` (zero SQL `OFFSET`).
4. Materialize `Student.TotalPoints` (`bigint`), atomically updated via `ExecuteUpdate` after `ScoreTransaction` inserts in `AppDbContext.SaveChanges*`, enabling O(1) score lookups and indexed Top-N leaderboards/PDFs/digests.

## Consequences
- Predictable O(log N) seek performance independent of page depth and insert/delete stability.
- Tampered, malformed, or oversized (>512 char) cursors fail fast with HTTP `400 Bad Request`.
