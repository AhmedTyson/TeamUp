/**
 * @date 2026-11-22
 * @purpose Read-only Append-Only Score Transactions Ledger table with colored badges for ScoreSourceType.
 */
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { History, Loader2 } from "lucide-react";
import {
  gamificationApi,
  type PagedResult,
  type ScoreSourceType,
  type ScoreTransactionDto,
} from "@/api";
import {
  Badge,
  CursorPagination,
  DataTable,
  EmptyState,
  ErrorBanner,
  type BadgeVariant,
  type DataTableColumn,
} from "@/components/ui";
import { useCursorState } from "@/hooks/useCursorState";
import { formatDateTime } from "@/lib/formatters";
import { queryKeys } from "@/lib/queryKeys";

export interface ScoreLedgerTableProps {
  studentId: number;
  initialPageData?: PagedResult<ScoreTransactionDto>;
}

const SOURCE_PILL_MAP: Record<ScoreSourceType, { variant: BadgeVariant; label: string }> = {
  EventAttendance: { variant: "success", label: "Event Attendance" },
  TaskCompleted: { variant: "accent", label: "Task Completed" },
  ProjectDelivered: { variant: "default", label: "Project Delivered" },
  Manual: { variant: "warning", label: "Manual Adjustment" },
  AttendanceRevocation: { variant: "danger", label: "Attendance Revoked" },
};

function renderSourcePill(source: ScoreSourceType) {
  const meta = SOURCE_PILL_MAP[source];
  return (
    <Badge variant={meta?.variant ?? "default"} size="sm">
      {meta?.label ?? source}
    </Badge>
  );
}

export function ScoreLedgerTable({ studentId, initialPageData }: ScoreLedgerTableProps) {
  const cursorState = useCursorState(1);
  const page = cursorState.page;
  const pageSize = 15;
  const usingInitialPage = page === 1 && !cursorState.cursor && initialPageData !== undefined;

  const ledgerQuery = useQuery({
    queryKey: [...queryKeys.gamification.ledger(studentId), cursorState.queryArgs, pageSize],
    queryFn: ({ signal }) =>
      gamificationApi.getScoreTransactions(studentId, { ...cursorState.queryArgs, pageSize }, signal),
    placeholderData: keepPreviousData,
    enabled: studentId > 0 && !usingInitialPage,
  });

  const pageData = usingInitialPage ? initialPageData : ledgerQuery.data;
  const items = pageData?.items ?? [];
  const totalCount = pageData?.totalCount ?? 0;
  const isLoading = !usingInitialPage && ledgerQuery.isLoading;
  const isError = !usingInitialPage && ledgerQuery.isError;

  const columns: readonly DataTableColumn<ScoreTransactionDto>[] = [
    {
      key: "id",
      header: "Tx ID",
      cellClassName: "whitespace-nowrap",
      cell: (row) => (
        <span className="font-mono text-xs text-white/50">#{row.transactionId}</span>
      ),
    },
    {
      key: "points",
      header: "Points Awarded",
      cellClassName: "whitespace-nowrap",
      cell: (row) => (
        <span
          className={`font-mono text-xs font-bold tabular-nums ${
            row.points >= 0 ? "text-[#d3fb52]" : "text-red-400"
          }`}
        >
          {row.points >= 0 ? `+${row.points}` : row.points} pts
        </span>
      ),
    },
    {
      key: "source",
      header: "Source Type",
      cellClassName: "whitespace-nowrap",
      cell: (row) => renderSourcePill(row.sourceType),
    },
    {
      key: "reason",
      header: "Reason & Milestone Description",
      cellClassName: "min-w-0 break-words",
      cell: (row) => <span className="text-xs text-white/90">{row.reason}</span>,
    },
    {
      key: "createdAt",
      header: "Timestamp",
      cellClassName: "whitespace-nowrap",
      cell: (row) => (
        <span className="font-mono text-xs text-[#9ca3af]">
          {formatDateTime(row.createdAt)}
        </span>
      ),
    },
  ];

  return (
    <section className="space-y-4 rounded-3xl border border-white/[0.085] bg-[#1b1d26] p-5 sm:p-7">
      <div className="flex flex-col justify-between gap-2 border-b border-white/[0.08] pb-4 sm:flex-row sm:items-center">
        <div>
          <h2
            className="text-lg font-bold text-white uppercase tracking-wider"
            style={{ fontFamily: "var(--font-heading)" }}
          >
            Append-Only Score Ledger
          </h2>
          <p className="text-xs text-[#9ca3af]">
            Immutable transaction history of verified XP points awarded to your account.
          </p>
        </div>
        <span className="font-mono text-xs text-[#d3fb52] bg-[#d3fb52]/10 border border-[#d3fb52]/30 px-3 py-1 rounded-full w-fit">
          Read-Only Ledger
        </span>
      </div>

      {isLoading ? (
        <div className="flex min-h-[200px] flex-col items-center justify-center gap-3 text-sm text-[#9ca3af]">
          <Loader2 className="size-6 animate-spin text-[#d3fb52]" aria-hidden="true" />
          <span>Fetching ledger transactions…</span>
        </div>
      ) : isError ? (
        <ErrorBanner
          message={
            ledgerQuery.error instanceof Error
              ? ledgerQuery.error.message
              : "Unable to load score transactions ledger."
          }
          onRetry={() => void ledgerQuery.refetch()}
        />
      ) : items.length === 0 ? (
        <EmptyState
          icon={<History className="size-6" />}
          title="No score transactions recorded yet"
          description="Participate in university events, complete sprint tasks, or check in to workshops to earn your first XP."
        />
      ) : (
        <div className="space-y-4">
          <DataTable
            columns={columns}
            data={items}
            keyExtractor={(row) => row.transactionId}
            isFetching={!usingInitialPage && ledgerQuery.isFetching}
            caption="Score transactions ledger"
          />

          {pageData && (pageData.hasNextPage || pageData.hasPreviousPage || pageData.totalPages > 1) && (
            <CursorPagination
              page={page}
              pageSize={pageSize}
              itemCount={items.length}
              totalCount={totalCount}
              hasNextPage={Boolean(pageData.hasNextPage)}
              hasPreviousPage={Boolean(pageData.hasPreviousPage) || page > 1}
              nextCursor={pageData.nextCursor}
              previousCursor={pageData.previousCursor}
              isFetching={!usingInitialPage && ledgerQuery.isFetching}
              onNext={cursorState.goNext}
              onPrevious={cursorState.goPrevious}
              onFirst={cursorState.reset}
            />
          )}
        </div>
      )}
    </section>
  );
}

