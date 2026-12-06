/**
 * @date 2026-11-22
 * @purpose Campus Leaderboard (/leaderboard) with Top 3 Electric Lime podium cards and paginated ranking table.
 */
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Loader2, Medal, RefreshCw, Trophy } from "lucide-react";
import { useState } from "react";
import { Link } from "react-router-dom";
import { gamificationApi, type LeaderboardEntryDto } from "@/api";
import {
  Avatar,
  Badge,
  CursorPagination,
  DataTable,
  EmptyState,
  ErrorBanner,
  SearchInput,
  VerifiedStudentBadge,
  type DataTableColumn,
} from "@/components/ui";
import { useCursorState } from "@/hooks/useCursorState";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { cn } from "@/lib/cn";
import { queryKeys } from "@/lib/queryKeys";

export function CampusLeaderboardPage() {
  useDocumentTitle("Campus Leaderboard");
  const cursorState = useCursorState(1);
  const [search, setSearch] = useState("");
  const pageSize = 20;

  const leaderboardQuery = useQuery({
    queryKey: queryKeys.gamification.leaderboard({ ...cursorState.queryArgs, pageSize }),
    queryFn: ({ signal }) =>
      gamificationApi.getLeaderboard({ ...cursorState.queryArgs, pageSize }, signal),
    placeholderData: keepPreviousData,
    staleTime: 60_000,
  });

  const page = cursorState.page;
  const rawItems = leaderboardQuery.data?.items ?? [];
  const totalCount = leaderboardQuery.data?.totalCount ?? 0;
  const updatedLabel = leaderboardQuery.dataUpdatedAt
    ? new Date(leaderboardQuery.dataUpdatedAt).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
    : null;

  // Filter client-side if search text provided
  const q = search.trim().toLowerCase();
  const filteredItems = rawItems.filter(
    (item) =>
      !q ||
      `${item.firstName} ${item.lastName}`.toLowerCase().includes(q) ||
      item.universityName.toLowerCase().includes(q) ||
      item.facultyName.toLowerCase().includes(q),
  );

  const top3 = page === 1 && !q ? rawItems.slice(0, 3) : [];
  const tableItems = page === 1 && !q ? filteredItems.slice(3) : filteredItems;

  const columns: readonly DataTableColumn<LeaderboardEntryDto>[] = [
    {
      key: "rank",
      header: "Rank",
      headerClassName: "w-[68px] sm:w-[76px]",
      cellClassName: "whitespace-nowrap",
      cell: (row) => (
        <span
          className={cn(
            "inline-flex size-7 items-center justify-center rounded-lg font-mono text-xs font-bold tabular-nums",
            row.rank === 1
              ? "bg-[#d3fb52] text-[#14151c]"
              : row.rank === 2
                ? "bg-[#10b981] text-[#14151c]"
                : row.rank === 3
                  ? "bg-[#15733f] text-white"
                  : "bg-white/10 text-white/80",
          )}
        >
          #{row.rank}
        </span>
      ),
    },
    {
      key: "student",
      header: "Student Builder",
      headerClassName: "sm:w-[37%]",
      cellClassName: "min-w-0",
      cell: (row) => {
        const fullName = `${row.firstName} ${row.lastName}`;
        return (
          <Link
            to={`/students/${row.studentId}`}
            className="group flex min-w-0 items-center gap-3 focus-visible:outline-none"
          >
            <Avatar
              src={row.photoUrl ?? undefined}
              name={fullName}
              size="sm"
              className="shrink-0 ring-1 ring-white/15 group-hover:ring-[#d3fb52]"
            />
            <div className="min-w-0 flex-1">
              <p className="flex min-w-0 items-center gap-1.5 font-semibold text-white transition-colors group-hover:text-[#d3fb52]">
                <span title={fullName} className="truncate">{fullName}</span>
                <VerifiedStudentBadge verified={Boolean(row.isEmailVerified)} compact />
              </p>
              <p title={row.facultyName} className="truncate text-[11px] text-[#9ca3af]">{row.facultyName}</p>
            </div>
          </Link>
        );
      },
    },
    {
      key: "university",
      header: "University",
      headerClassName: "sm:w-[32%]",
      cellClassName: "min-w-0",
      cell: (row) => (
        <span
          title={row.universityName}
          className="block truncate text-xs font-medium text-white/80"
        >
          {row.universityName}
        </span>
      ),
    },
    {
      key: "level",
      header: "Level",
      headerClassName: "w-[96px] sm:w-[112px]",
      cellClassName: "whitespace-nowrap",
      cell: (row) => (
        <Badge variant="accent" size="sm">
          Level {row.level}
        </Badge>
      ),
    },
    {
      key: "points",
      header: "Verified XP",
      headerClassName: "w-[112px] sm:w-[132px] text-right",
      cellClassName: "whitespace-nowrap text-right",
      cell: (row) => (
        <span className="font-mono text-xs font-bold tabular-nums text-[#d3fb52]">
          {row.totalPoints.toLocaleString()} XP
        </span>
      ),
    },
  ];

  return (
    <div className="space-y-8">
      {/* Top Hero Section */}
      <section className="teamup-hero-bg overflow-hidden rounded-[28px] border border-white/12 p-6 text-center shadow-2xl sm:p-10">
        <Badge variant="accent" size="sm">
          Campus Merit &amp; Achievement
        </Badge>
        <h1
          className="mt-3 break-words font-bold uppercase text-[#d3fb52]"
          style={{
            fontFamily: "var(--font-display)",
            fontSize: "clamp(2rem, 6.5vw, 5rem)",
            lineHeight: 0.9,
            letterSpacing: "-0.025em",
          }}
        >
          CAMPUS LEADERBOARD
        </h1>
        <p className="mx-auto mt-3 max-w-xl text-sm leading-relaxed text-white/85 sm:text-base">
          Points awarded from completed sprint tasks, QR-verified workshop sessions, and shipped
          campus projects.
        </p>

        {/* Top 3 Podium Cards */}
        {top3.length > 0 && (
          <div className="mx-auto mt-8 grid max-w-4xl grid-cols-1 gap-4 sm:grid-cols-3">
            {/* Rank 2 (Silver / Emerald) */}
            {top3[1] && (
              <Link
                to={`/students/${top3[1].studentId}`}
                className="group order-2 flex min-w-0 flex-col items-center justify-between rounded-2xl border border-white/10 bg-[#1b1d26]/90 p-5 text-center shadow-lg backdrop-blur-md transition-all hover:-translate-y-0.5 hover:border-[#10b981]/60 sm:order-1 sm:translate-y-3"
              >
                <div className="relative">
                  <Avatar
                    src={top3[1].photoUrl ?? undefined}
                    name={`${top3[1].firstName} ${top3[1].lastName}`}
                    size="lg"
                    className="ring-4 ring-[#10b981]"
                  />
                  <span className="absolute -bottom-2 left-1/2 -translate-x-1/2 rounded-full bg-[#10b981] px-2 py-0.5 text-[10px] font-black text-[#14151c]">
                    #2
                  </span>
                </div>
                <div className="mt-4 w-full min-w-0 space-y-1">
                  <span className="flex min-w-0 items-center justify-center gap-1.5 font-bold text-white transition-colors group-hover:text-[#d3fb52]">
                    <span title={`${top3[1].firstName} ${top3[1].lastName}`} className="truncate">
                      {top3[1].firstName} {top3[1].lastName}
                    </span>
                    <VerifiedStudentBadge verified={Boolean(top3[1].isEmailVerified)} compact />
                  </span>
                  <p title={top3[1].universityName} className="truncate text-xs text-[#9ca3af]">{top3[1].universityName}</p>
                </div>
                <div className="mt-3 flex items-center gap-2">
                  <Badge variant="success" size="sm">
                    Lvl {top3[1].level}
                  </Badge>
                  <span className="font-mono text-xs font-bold text-[#10b981]">
                    {top3[1].totalPoints.toLocaleString()} XP
                  </span>
                </div>
              </Link>
            )}

            {/* Rank 1 (Gold / Lime) */}
            {top3[0] && (
              <Link
                to={`/students/${top3[0].studentId}`}
                className="group order-1 flex min-w-0 flex-col items-center justify-between rounded-2xl border-2 border-[#d3fb52] bg-[#1b1d26] p-6 text-center shadow-[0_0_36px_rgba(211,251,82,0.18)] transition-all hover:shadow-[0_0_44px_rgba(211,251,82,0.28)] sm:order-2 sm:-translate-y-2"
              >
                <div className="relative">
                  <Avatar
                    src={top3[0].photoUrl ?? undefined}
                    name={`${top3[0].firstName} ${top3[0].lastName}`}
                    size="lg"
                    className="ring-4 ring-[#d3fb52]"
                  />
                  <span className="absolute -bottom-2 left-1/2 -translate-x-1/2 flex items-center gap-1 rounded-full bg-[#d3fb52] px-2.5 py-0.5 text-xs font-black text-[#14151c]">
                    <Trophy className="size-3" aria-hidden="true" />
                    #1
                  </span>
                </div>
                <div className="mt-4 w-full min-w-0 space-y-1">
                  <span className="flex min-w-0 items-center justify-center gap-1.5 text-base font-bold text-white transition-colors group-hover:text-[#d3fb52]">
                    <span title={`${top3[0].firstName} ${top3[0].lastName}`} className="truncate">
                      {top3[0].firstName} {top3[0].lastName}
                    </span>
                    <VerifiedStudentBadge verified={Boolean(top3[0].isEmailVerified)} compact />
                  </span>
                  <p title={top3[0].universityName} className="truncate text-xs text-[#9ca3af]">{top3[0].universityName}</p>
                </div>
                <div className="mt-3 flex items-center gap-2">
                  <Badge variant="accent" size="sm">
                    Lvl {top3[0].level}
                  </Badge>
                  <span className="font-mono text-sm font-bold text-[#d3fb52]">
                    {top3[0].totalPoints.toLocaleString()} XP
                  </span>
                </div>
              </Link>
            )}

            {/* Rank 3 (Bronze / Forest) */}
            {top3[2] && (
              <Link
                to={`/students/${top3[2].studentId}`}
                className="group order-3 flex min-w-0 flex-col items-center justify-between rounded-2xl border border-white/10 bg-[#1b1d26]/90 p-5 text-center shadow-lg backdrop-blur-md transition-all hover:-translate-y-0.5 hover:border-[#15733f]/80 sm:translate-y-5"
              >
                <div className="relative">
                  <Avatar
                    src={top3[2].photoUrl ?? undefined}
                    name={`${top3[2].firstName} ${top3[2].lastName}`}
                    size="lg"
                    className="ring-4 ring-[#15733f]"
                  />
                  <span className="absolute -bottom-2 left-1/2 -translate-x-1/2 rounded-full bg-[#15733f] px-2 py-0.5 text-[10px] font-black text-white">
                    #3
                  </span>
                </div>
                <div className="mt-4 w-full min-w-0 space-y-1">
                  <span className="flex min-w-0 items-center justify-center gap-1.5 font-bold text-white transition-colors group-hover:text-[#d3fb52]">
                    <span title={`${top3[2].firstName} ${top3[2].lastName}`} className="truncate">
                      {top3[2].firstName} {top3[2].lastName}
                    </span>
                    <VerifiedStudentBadge verified={Boolean(top3[2].isEmailVerified)} compact />
                  </span>
                  <p title={top3[2].universityName} className="truncate text-xs text-[#9ca3af]">{top3[2].universityName}</p>
                </div>
                <div className="mt-3 flex items-center gap-2">
                  <Badge variant="default" size="sm">
                    Lvl {top3[2].level}
                  </Badge>
                  <span className="font-mono text-xs font-bold text-[#10b981]">
                    {top3[2].totalPoints.toLocaleString()} XP
                  </span>
                </div>
              </Link>
            )}
          </div>
        )}
      </section>

      {/* Standings Table Section */}
      <section className="space-y-4 rounded-3xl border border-white/[0.085] bg-[#1b1d26] p-4 sm:p-7">
        <div className="flex flex-col justify-between gap-3 sm:flex-row sm:items-center border-b border-white/[0.08] pb-4">
          <div>
            <h2
              className="text-lg font-bold text-white"
              style={{ fontFamily: "var(--font-heading)" }}
            >
              All Ranked Student Builders
            </h2>
            <p className="text-xs text-[#9ca3af]">
              Standings update automatically as milestones are delivered and attendances verified.
              {updatedLabel ? <span className="ml-2 font-mono text-white/50">· Updated {updatedLabel}</span> : null}
            </p>
          </div>

          <div className="flex items-center gap-3">
            <SearchInput
              value={search}
              onChange={setSearch}
              placeholder="Search builder or university..."
              containerClassName="w-full sm:w-72"
            />
            <button
              type="button"
              aria-label="Refresh leaderboard"
              onClick={() => void leaderboardQuery.refetch()}
              className="inline-flex size-9 cursor-pointer items-center justify-center rounded-xl border border-white/10 bg-[#14151c] text-white/80 hover:border-[#d3fb52]/40 hover:text-white"
            >
              <RefreshCw
                className={`size-4 ${leaderboardQuery.isFetching ? "animate-spin text-[#d3fb52]" : ""}`}
              />
            </button>
          </div>
        </div>

        {leaderboardQuery.isLoading ? (
          <div className="flex min-h-[260px] flex-col items-center justify-center gap-3 text-sm text-[#9ca3af]">
            <Loader2 className="size-6 animate-spin text-[#d3fb52]" aria-hidden="true" />
            <span>Calculating campus standings…</span>
          </div>
        ) : leaderboardQuery.isError ? (
          <ErrorBanner
            message={
              leaderboardQuery.error instanceof Error
                ? leaderboardQuery.error.message
                : "Unable to load leaderboard standings."
            }
            onRetry={() => void leaderboardQuery.refetch()}
          />
        ) : tableItems.length === 0 ? (
          top3.length > 0 && !q ? (
            <p className="rounded-2xl border border-dashed border-white/10 bg-[#14151c]/50 px-4 py-6 text-center text-xs text-[#9ca3af]">
              All {top3.length} ranked student {top3.length === 1 ? "builder is" : "builders are"} featured on the podium above.
            </p>
          ) : (
            <EmptyState
              icon={<Medal className="size-6" />}
              title="No leaderboard entries found"
              description="No student rankings matched your search query."
            />
          )
        ) : (
          <div className="space-y-4">
            <DataTable
              columns={columns}
              data={tableItems}
              keyExtractor={(row) => row.studentId}
              isFetching={leaderboardQuery.isFetching}
              stickyFirstColumn
              tableClassName="min-w-[600px] sm:min-w-0 sm:table-fixed"
              caption="Campus leaderboard standings"
            />

            {leaderboardQuery.data &&
              (leaderboardQuery.data.hasNextPage ||
                leaderboardQuery.data.hasPreviousPage ||
                leaderboardQuery.data.totalPages > 1) && (
                <CursorPagination
                  page={page}
                  pageSize={pageSize}
                  itemCount={rawItems.length}
                  totalCount={totalCount}
                  hasNextPage={Boolean(leaderboardQuery.data.hasNextPage)}
                  hasPreviousPage={Boolean(leaderboardQuery.data.hasPreviousPage) || page > 1}
                  nextCursor={leaderboardQuery.data.nextCursor}
                  previousCursor={leaderboardQuery.data.previousCursor}
                  isFetching={leaderboardQuery.isFetching}
                  onNext={cursorState.goNext}
                  onPrevious={cursorState.goPrevious}
                  onFirst={cursorState.reset}
                />
              )}
          </div>
        )}
      </section>
    </div>
  );
}
