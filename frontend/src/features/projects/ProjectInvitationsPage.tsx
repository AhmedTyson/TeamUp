/**
 * @date 2026-12-06
 * @purpose Student Project Invitations Inbox (/projects/invitations) displaying incoming squad proposals with status filters, expiry countdowns, and Accept/Decline actions.
 */
import {
  ArrowUpRight,
  Briefcase,
  Check,
  Clock,
  FolderKanban,
  MailOpen,
  Users,
  X,
} from "lucide-react";
import { useMemo, useState } from "react";
import { Link, useSearchParams } from "react-router-dom";
import {
  INVITATION_STATUSES,
  type InvitationStatus,
  type ProjectInvitationDto,
} from "@/api";
import {
  Avatar,
  Badge,
  Button,
  ConfirmDialog,
  EmptyState,
  ErrorBanner,
  SkeletonCard,
  StatusPill,
} from "@/components/ui";
import { formatDateTime, formatRelativeExpiry } from "@/lib/formatters";
import {
  useAcceptInvitationMutation,
  useMyInvitationsQuery,
  useRejectInvitationMutation,
} from "./hooks/useInvitationHooks";

type FilterValue = "All" | InvitationStatus;

const FILTER_OPTIONS: readonly FilterValue[] = [
  "All",
  INVITATION_STATUSES.Pending,
  INVITATION_STATUSES.Accepted,
  INVITATION_STATUSES.Rejected,
  INVITATION_STATUSES.Cancelled,
];

function parseStatusParam(raw: string | null): FilterValue {
  if (
    raw === INVITATION_STATUSES.Pending ||
    raw === INVITATION_STATUSES.Accepted ||
    raw === INVITATION_STATUSES.Rejected ||
    raw === INVITATION_STATUSES.Cancelled
  ) {
    return raw;
  }
  return "All";
}

export function ProjectInvitationsPage() {
  const [searchParams, setSearchParams] = useSearchParams();
  const activeFilter = parseStatusParam(searchParams.get("status"));
  const [declineTarget, setDeclineTarget] = useState<ProjectInvitationDto | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  const invitationsQuery = useMyInvitationsQuery();
  const acceptMutation = useAcceptInvitationMutation();
  const rejectMutation = useRejectInvitationMutation();

  const allInvitations = invitationsQuery.data ?? [];

  const counts = useMemo(() => {
    const map: Record<FilterValue, number> = {
      All: allInvitations.length,
      Pending: 0,
      Accepted: 0,
      Rejected: 0,
      Cancelled: 0,
    };
    for (const inv of allInvitations) {
      map[inv.status] = (map[inv.status] ?? 0) + 1;
    }
    return map;
  }, [allInvitations]);

  const activePendingCount = useMemo(
    () =>
      allInvitations.filter(
        (i) => i.status === INVITATION_STATUSES.Pending && !i.isExpired,
      ).length,
    [allInvitations],
  );

  const visibleInvitations = useMemo(
    () =>
      activeFilter === "All"
        ? allInvitations
        : allInvitations.filter((inv) => inv.status === activeFilter),
    [allInvitations, activeFilter],
  );

  const selectFilter = (next: FilterValue) => {
    const updated = new URLSearchParams(searchParams);
    if (next === "All") {
      updated.delete("status");
    } else {
      updated.set("status", next);
    }
    setSearchParams(updated, { replace: true });
  };

  const handleAccept = async (inv: ProjectInvitationDto) => {
    setActionError(null);
    try {
      await acceptMutation.mutateAsync(inv.invitationId);
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : "Could not accept invitation.");
    }
  };

  const handleConfirmDecline = async () => {
    if (!declineTarget) return;
    setActionError(null);
    try {
      await rejectMutation.mutateAsync(declineTarget.invitationId);
      setDeclineTarget(null);
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : "Could not decline invitation.");
    }
  };

  return (
    <div className="space-y-6">
      {/* Dark Editorial Header */}
      <header className="rounded-[28px] border border-white/10 bg-[radial-gradient(ellipse_at_85%_0%,rgba(211,251,82,0.16),transparent_50%),linear-gradient(135deg,#1b1d26,#14151c)] p-6 shadow-2xl sm:p-8">
        <div className="flex flex-col justify-between gap-5 sm:flex-row sm:items-end">
          <div className="space-y-2.5">
            <div className="flex flex-wrap items-center gap-2">
              <Badge variant="accent">Squad Proposals</Badge>
              {activePendingCount > 0 && (
                <span className="inline-flex items-center gap-1.5 rounded-full border border-amber-400/35 bg-amber-500/15 px-2.5 py-0.5 text-xs font-semibold text-amber-200 tabular-nums">
                  <span className="size-1.5 rounded-full bg-amber-300" aria-hidden="true" />
                  {activePendingCount} awaiting response
                </span>
              )}
            </div>
            <h1
              className="text-3xl font-bold tracking-tight text-white sm:text-4xl"
              style={{ fontFamily: "var(--font-heading)" }}
            >
              Project Invitations
            </h1>
            <p className="max-w-2xl text-sm text-[#9ca3af]">
              Review direct invitations sent by project leads across campus. Accepting reserves your
              role immediately and adds you to the team sprint board.
            </p>
          </div>

          <div className="flex flex-wrap items-center gap-2.5">
            <Link
              to="/projects"
              className="inline-flex min-h-[40px] items-center gap-2 rounded-xl border border-white/15 bg-white/[0.04] px-4 text-xs font-semibold text-white transition-colors hover:border-[#d3fb52]/40 hover:text-[#d3fb52] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52] sm:text-sm"
            >
              <FolderKanban className="size-4" aria-hidden="true" />
              Explore projects
            </Link>
          </div>
        </div>
      </header>

      {/* Status Filter Pills */}
      <div
        role="group"
        aria-label="Filter invitations by status"
        className="no-scrollbar flex items-center gap-2 overflow-x-auto border-b border-white/[0.08] pb-3"
      >
        {FILTER_OPTIONS.map((option) => {
          const isActive = activeFilter === option;
          return (
            <button
              key={option}
              type="button"
              aria-pressed={isActive}
              onClick={() => selectFilter(option)}
              className={`inline-flex min-h-[40px] shrink-0 cursor-pointer items-center gap-2 rounded-xl px-3.5 py-2 text-xs font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52] sm:min-h-[36px] ${
                isActive
                  ? "bg-[#d3fb52] text-[#14151c]"
                  : "border border-white/10 bg-[#1b1d26] text-white/75 hover:border-[#d3fb52]/35 hover:text-white"
              }`}
            >
              <span>{option}</span>
              <span
                className={`rounded-full px-1.5 py-0.5 font-mono text-[11px] tabular-nums ${
                  isActive ? "bg-[#14151c]/15 text-[#14151c]" : "bg-white/10 text-white/65"
                }`}
              >
                {counts[option]}
              </span>
            </button>
          );
        })}
      </div>

      {actionError && (
        <ErrorBanner message={actionError} onRetry={() => setActionError(null)} />
      )}

      {/* Content */}
      {invitationsQuery.isLoading ? (
        <div className="grid gap-4 lg:grid-cols-2">
          <SkeletonCard />
          <SkeletonCard />
        </div>
      ) : invitationsQuery.isError ? (
        <ErrorBanner
          error={invitationsQuery.error}
          onRetry={() => void invitationsQuery.refetch()}
        />
      ) : visibleInvitations.length === 0 ? (
        <EmptyState
          icon={<MailOpen className="size-6" />}
          title={
            activeFilter === "All"
              ? "No project invitations yet"
              : `No ${activeFilter.toLowerCase()} invitations`
          }
          description={
            activeFilter === "All"
              ? "Keep your skills and proficiency levels up to date so project creators discover you in Recommended Candidates."
              : "Switch status tabs to inspect your other squad invitations."
          }
          action={
            activeFilter === "All" ? (
              <div className="flex flex-wrap justify-center gap-2">
                <Link
                  to="/skills"
                  className="inline-flex h-9 items-center rounded-xl bg-[#d3fb52] px-4 text-xs font-bold text-[#14151c] hover:bg-[#deff6e]"
                >
                  Update my skills
                </Link>
                <Link
                  to="/projects"
                  className="inline-flex h-9 items-center rounded-xl border border-white/15 px-4 text-xs font-semibold text-white hover:border-[#d3fb52]/40"
                >
                  Browse projects
                </Link>
              </div>
            ) : (
              <Button variant="outline" size="sm" onClick={() => selectFilter("All")}>
                Show all invitations
              </Button>
            )
          }
        />
      ) : (
        <div className="grid gap-4">
          {visibleInvitations.map((inv) => {
            const isActionable =
              inv.status === INVITATION_STATUSES.Pending && !inv.isExpired;
            const expiryLabel =
              inv.status === INVITATION_STATUSES.Pending
                ? formatRelativeExpiry(inv.expiresAt, inv.isExpired)
                : null;
            const isAcceptingThis =
              acceptMutation.isPending && acceptMutation.variables === inv.invitationId;
            const isDecliningThis =
              rejectMutation.isPending && rejectMutation.variables === inv.invitationId;

            return (
              <article
                key={inv.invitationId}
                className={`overflow-hidden rounded-2xl border bg-[#1b1d26] transition-colors ${
                  isActionable
                    ? "border-[#d3fb52]/30 shadow-[0_12px_36px_-18px_rgba(211,251,82,0.28)]"
                    : "border-white/10"
                }`}
              >
                <div className="flex flex-col gap-5 p-5 sm:flex-row sm:p-6">
                  {/* Optional Project Cover Thumbnail */}
                  <Link
                    to={`/projects/${inv.projectId}`}
                    className="relative h-36 w-full shrink-0 overflow-hidden rounded-xl border border-white/10 bg-[linear-gradient(135deg,#222532,#14151c)] sm:h-auto sm:w-44"
                  >
                    {inv.projectCoverImageUrl ? (
                      <img
                        src={inv.projectCoverImageUrl}
                        alt={inv.projectTitle}
                        loading="lazy"
                        className="h-full w-full object-cover transition-transform duration-300 hover:scale-105"
                      />
                    ) : (
                      <div className="flex h-full w-full items-center justify-center">
                        <FolderKanban className="size-8 text-[#d3fb52]/60" aria-hidden="true" />
                      </div>
                    )}
                    <div className="absolute left-2 top-2">
                      <StatusPill status={inv.projectStatus} />
                    </div>
                  </Link>

                  {/* Proposal Details */}
                  <div className="flex min-w-0 flex-1 flex-col justify-between gap-4">
                    <div className="space-y-3">
                      <div className="flex flex-wrap items-start justify-between gap-3">
                        <div className="min-w-0 space-y-1">
                          <div className="flex flex-wrap items-center gap-2">
                            <StatusPill status={inv.isExpired && inv.status === INVITATION_STATUSES.Pending ? "Expired" : inv.status} />
                            <span className="inline-flex items-center gap-1 rounded-full border border-[#d3fb52]/30 bg-[#d3fb52]/10 px-2.5 py-0.5 text-[11px] font-semibold text-[#d3fb52]">
                              <Briefcase className="size-3" aria-hidden="true" />
                              {inv.proposedRole || "Member"}
                            </span>
                            {expiryLabel && (
                              <span
                                className={`inline-flex items-center gap-1 text-[11px] font-medium ${
                                  inv.isExpired ? "text-red-300" : "text-amber-200/90"
                                }`}
                              >
                                <Clock className="size-3" aria-hidden="true" />
                                {expiryLabel}
                              </span>
                            )}
                          </div>
                          <h2
                            className="text-xl font-bold text-white"
                            style={{ fontFamily: "var(--font-heading)" }}
                          >
                            <Link
                              to={`/projects/${inv.projectId}`}
                              className="inline-flex items-center gap-1.5 transition-colors hover:text-[#d3fb52]"
                            >
                              <span>{inv.projectTitle}</span>
                              <ArrowUpRight className="size-4 shrink-0 opacity-70" aria-hidden="true" />
                            </Link>
                          </h2>
                        </div>

                        <span className="inline-flex shrink-0 items-center gap-1.5 rounded-xl border border-white/10 bg-[#14151c] px-3 py-1.5 font-mono text-xs text-white/80 tabular-nums">
                          <Users className="size-3.5 text-[#d3fb52]" aria-hidden="true" />
                          {inv.currentMemberCount}/{inv.maxTeamSize} seats
                        </span>
                      </div>

                      <p className="line-clamp-2 text-sm leading-relaxed text-white/65">
                        {inv.projectDescription}
                      </p>

                      {inv.message && (
                        <blockquote className="rounded-xl border border-white/[0.07] bg-[#14151c]/90 px-4 py-3 text-xs italic leading-relaxed text-white/80">
                          &ldquo;{inv.message}&rdquo;
                        </blockquote>
                      )}
                    </div>

                    <div className="flex flex-wrap items-center justify-between gap-3 border-t border-white/[0.07] pt-3">
                      <div className="flex flex-wrap items-center gap-3 text-xs text-white/55">
                        <Link
                          to={`/students/${inv.senderId}`}
                          className="inline-flex items-center gap-2 font-medium text-white/85 transition-colors hover:text-[#d3fb52]"
                        >
                          <Avatar
                            src={inv.senderPhotoUrl ?? undefined}
                            name={inv.senderName}
                            size="xs"
                          />
                          <span>Invited by {inv.senderName}</span>
                        </Link>
                        <span aria-hidden="true">·</span>
                        <span className="font-mono text-[11px]">
                          Sent {formatDateTime(inv.createdAt)}
                        </span>
                        {inv.respondedAt && (
                          <>
                            <span aria-hidden="true">·</span>
                            <span className="font-mono text-[11px]">
                              Updated {formatDateTime(inv.respondedAt)}
                            </span>
                          </>
                        )}
                      </div>

                      <div className="flex flex-wrap items-center gap-2">
                        {isActionable ? (
                          <>
                            <Button
                              size="sm"
                              variant="outline"
                              disabled={acceptMutation.isPending || rejectMutation.isPending}
                              isLoading={isDecliningThis}
                              leftIcon={<X className="size-3.5" aria-hidden="true" />}
                              onClick={() => setDeclineTarget(inv)}
                            >
                              Decline
                            </Button>
                            <Button
                              size="sm"
                              variant="primary"
                              disabled={acceptMutation.isPending || rejectMutation.isPending}
                              isLoading={isAcceptingThis}
                              leftIcon={<Check className="size-3.5" aria-hidden="true" />}
                              onClick={() => void handleAccept(inv)}
                            >
                              Accept &amp; join
                            </Button>
                          </>
                        ) : (
                          <Link
                            to={`/projects/${inv.projectId}`}
                            className="inline-flex min-h-[36px] items-center gap-1.5 rounded-xl border border-white/12 bg-[#14151c] px-3 text-xs font-semibold text-white/85 transition-colors hover:border-[#d3fb52]/40 hover:text-[#d3fb52]"
                          >
                            View workspace
                            <ArrowUpRight className="size-3.5" aria-hidden="true" />
                          </Link>
                        )}
                      </div>
                    </div>
                  </div>
                </div>
              </article>
            );
          })}
        </div>
      )}

      <ConfirmDialog
        open={Boolean(declineTarget)}
        onClose={() => setDeclineTarget(null)}
        onConfirm={handleConfirmDecline}
        title="Decline project invitation?"
        description={
          declineTarget
            ? `Declining "${declineTarget.projectTitle}" releases your reserved seat back to ${declineTarget.senderName}'s team. They can still re-invite you later if seats remain.`
            : ""
        }
        confirmLabel="Decline invitation"
        variant="danger"
        isLoading={rejectMutation.isPending}
      />
    </div>
  );
}
