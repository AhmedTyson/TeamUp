/**
 * @date 2026-12-06
 * @purpose Creator-only Invitations management tab inside ProjectDetailPage with seat-reservation meter, filters, Cancel, Re-invite, and "+ Invite student" modal.
 */
import {
  Briefcase,
  Clock,
  MailPlus,
  RotateCcw,
  Users,
  XCircle,
} from "lucide-react";
import { useMemo, useState } from "react";
import { Link } from "react-router-dom";
import {
  INVITATION_STATUSES,
  PROJECT_STATUSES,
  type InvitationStatus,
  type ProjectInvitationDto,
  type ProjectStatus,
} from "@/api";
import {
  Avatar,
  Button,
  ConfirmDialog,
  EmptyState,
  ErrorBanner,
  SearchInput,
  StatusPill,
} from "@/components/ui";
import { formatDateTime, formatRelativeExpiry } from "@/lib/formatters";
import {
  useCancelInvitationMutation,
  useProjectInvitationsQuery,
} from "../hooks/useInvitationHooks";
import { InviteStudentModal, type InviteTargetStudent } from "./InviteStudentModal";

export interface ProjectInvitationsTabProps {
  projectId: number;
  projectTitle: string;
  projectStatus: ProjectStatus;
  teamSize: number;
  maxTeamSize: number;
  initialInvitations?: ProjectInvitationDto[] | null;
}

type StatusFilter = "All" | InvitationStatus;

const STATUS_FILTERS: readonly StatusFilter[] = [
  "All",
  INVITATION_STATUSES.Pending,
  INVITATION_STATUSES.Accepted,
  INVITATION_STATUSES.Rejected,
  INVITATION_STATUSES.Cancelled,
];

export function ProjectInvitationsTab({
  projectId,
  projectTitle,
  projectStatus,
  teamSize,
  maxTeamSize,
  initialInvitations,
}: ProjectInvitationsTabProps) {
  const [statusFilter, setStatusFilter] = useState<StatusFilter>("All");
  const [search, setSearch] = useState("");
  const [inviteModalOpen, setInviteModalOpen] = useState(false);
  const [reinviteTarget, setReinviteTarget] = useState<{
    student: InviteTargetStudent;
    role: string;
  } | null>(null);
  const [cancelTarget, setCancelTarget] = useState<ProjectInvitationDto | null>(null);

  const invitationsQuery = useProjectInvitationsQuery(projectId, undefined, true);
  const cancelMutation = useCancelInvitationMutation(projectId);

  const allInvitations = invitationsQuery.data ?? initialInvitations ?? [];

  const activePendingCount = useMemo(
    () =>
      allInvitations.filter(
        (i) => i.status === INVITATION_STATUSES.Pending && !i.isExpired,
      ).length,
    [allInvitations],
  );

  const counts = useMemo(() => {
    const map: Record<StatusFilter, number> = {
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

  const filtered = useMemo(() => {
    const needle = search.trim().toLowerCase();
    return allInvitations.filter((inv) => {
      if (statusFilter !== "All" && inv.status !== statusFilter) return false;
      if (!needle) return true;
      return (
        inv.studentName.toLowerCase().includes(needle) ||
        inv.proposedRole.toLowerCase().includes(needle) ||
        (inv.studentUniversityName?.toLowerCase().includes(needle) ?? false) ||
        (inv.studentFacultyName?.toLowerCase().includes(needle) ?? false)
      );
    });
  }, [allInvitations, statusFilter, search]);

  const openSeats = Math.max(0, maxTeamSize - teamSize - activePendingCount);
  const canInviteMore = projectStatus === PROJECT_STATUSES.Recruiting && openSeats > 0;
  const memberPct = maxTeamSize > 0 ? Math.min(100, (teamSize / maxTeamSize) * 100) : 0;
  const reservedPct =
    maxTeamSize > 0 ? Math.min(100 - memberPct, (activePendingCount / maxTeamSize) * 100) : 0;

  return (
    <section className="space-y-5">
      {/* Header + CTA */}
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h2 className="text-xl font-semibold text-white">Outgoing invitations</h2>
          <p className="mt-1 text-sm text-white/55">
            Active pending invitations reserve team seats until accepted, declined, cancelled, or expired.
          </p>
        </div>
        <Button
          variant="primary"
          size="sm"
          disabled={!canInviteMore}
          leftIcon={<MailPlus className="size-4" aria-hidden="true" />}
          onClick={() => {
            setReinviteTarget(null);
            setInviteModalOpen(true);
          }}
        >
          Invite student
        </Button>
      </div>

      {/* Seat-Reservation Meter */}
      <div className="space-y-2.5 rounded-2xl border border-white/10 bg-[#1b1d26] p-4 sm:p-5">
        <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
          <span className="inline-flex items-center gap-2 font-semibold text-white">
            <Users className="size-4 text-[#d3fb52]" aria-hidden="true" />
            Team seat reservation meter
          </span>
          <span className="font-mono text-white/80 tabular-nums">
            <strong className="text-emerald-300">{teamSize}</strong>{" "}
            {teamSize === 1 ? "member" : "members"} ·{" "}
            <strong className="text-amber-300">{activePendingCount}</strong> reserved ·{" "}
            <strong className="text-[#d3fb52]">{openSeats}</strong> open of {maxTeamSize}
          </span>
        </div>
        <div className="flex h-3 overflow-hidden rounded-full bg-[#14151c]">
          <div
            className="bg-emerald-400 transition-all duration-300"
            style={{ width: `${memberPct}%` }}
            aria-label={`${teamSize} confirmed team members`}
          />
          <div
            className="bg-amber-400 transition-all duration-300"
            style={{ width: `${reservedPct}%` }}
            aria-label={`${activePendingCount} seats reserved by pending invitations`}
          />
        </div>
        {projectStatus !== PROJECT_STATUSES.Recruiting && (
          <p className="text-xs text-white/50">
            Project status is <strong className="text-white/80">{projectStatus}</strong>. Switch back to Recruiting to send new invitations.
          </p>
        )}
        {projectStatus === PROJECT_STATUSES.Recruiting && openSeats === 0 && (
          <p className="text-xs text-amber-200/90">
            All {maxTeamSize} seats are filled or reserved. Cancel a pending invitation or expand maximum team size to invite more students.
          </p>
        )}
      </div>

      {/* Filters & Search */}
      <div className="flex flex-col justify-between gap-3 rounded-2xl border border-white/10 bg-[#1b1d26] p-3.5 md:flex-row md:items-center">
        <div
          role="group"
          aria-label="Filter outgoing invitations"
          className="no-scrollbar flex items-center gap-1.5 overflow-x-auto"
        >
          {STATUS_FILTERS.map((item) => {
            const active = statusFilter === item;
            return (
              <button
                key={item}
                type="button"
                aria-pressed={active}
                onClick={() => setStatusFilter(item)}
                className={`inline-flex min-h-[36px] shrink-0 cursor-pointer items-center gap-1.5 rounded-xl px-3 py-1.5 text-xs font-semibold transition-colors ${
                  active
                    ? "bg-[#d3fb52] text-[#14151c]"
                    : "bg-[#14151c] text-white/70 hover:text-white"
                }`}
              >
                <span>{item}</span>
                <span className="font-mono text-[10px] opacity-80 tabular-nums">
                  {counts[item]}
                </span>
              </button>
            );
          })}
        </div>
        <div className="w-full md:w-64">
          <SearchInput
            value={search}
            onChange={setSearch}
            placeholder="Search student or role…"
          />
        </div>
      </div>

      {invitationsQuery.isError && !initialInvitations && (
        <ErrorBanner
          error={invitationsQuery.error}
          onRetry={() => void invitationsQuery.refetch()}
        />
      )}

      {filtered.length === 0 ? (
        <EmptyState
          icon={<MailPlus className="size-6" />}
          title={
            allInvitations.length === 0
              ? "No invitations sent yet"
              : "No invitations match your filter"
          }
          description={
            allInvitations.length === 0
              ? "Invite matching teammates directly from here or select top builders from the Recommended Candidates tab."
              : "Try clearing the search query or switching to All invitations."
          }
          action={
            allInvitations.length === 0 && canInviteMore ? (
              <Button
                size="sm"
                variant="primary"
                onClick={() => {
                  setReinviteTarget(null);
                  setInviteModalOpen(true);
                }}
              >
                Send first invitation
              </Button>
            ) : allInvitations.length > 0 ? (
              <Button
                size="sm"
                variant="outline"
                onClick={() => {
                  setStatusFilter("All");
                  setSearch("");
                }}
              >
                Clear filters
              </Button>
            ) : undefined
          }
        />
      ) : (
        <div className="space-y-3">
          {filtered.map((inv) => {
            const isPending = inv.status === INVITATION_STATUSES.Pending;
            const expiryLabel = isPending
              ? formatRelativeExpiry(inv.expiresAt, inv.isExpired)
              : null;
            const canReinvite =
              canInviteMore &&
              (inv.status === INVITATION_STATUSES.Rejected ||
                inv.status === INVITATION_STATUSES.Cancelled ||
                (isPending && inv.isExpired));

            return (
              <article
                key={inv.invitationId}
                className="flex flex-col justify-between gap-4 rounded-2xl border border-white/10 bg-[#1b1d26] p-4 sm:flex-row sm:items-center"
              >
                <div className="min-w-0 space-y-2">
                  <div className="flex flex-wrap items-center gap-3">
                    <Link
                      to={`/students/${inv.studentId}`}
                      className="flex min-w-0 items-center gap-2.5 transition-opacity hover:opacity-85"
                    >
                      <Avatar
                        src={inv.studentPhotoUrl ?? undefined}
                        name={inv.studentName}
                        size="sm"
                      />
                      <div className="min-w-0">
                        <p className="truncate text-sm font-semibold text-white">
                          {inv.studentName}
                        </p>
                        {(inv.studentFacultyName || inv.studentUniversityName) && (
                          <p className="truncate text-xs text-white/50">
                            {[inv.studentFacultyName, inv.studentUniversityName]
                              .filter(Boolean)
                              .join(" · ")}
                          </p>
                        )}
                      </div>
                    </Link>
                    <StatusPill status={isPending && inv.isExpired ? "Expired" : inv.status} />
                    <span className="inline-flex items-center gap-1 rounded-full border border-white/10 bg-[#14151c] px-2.5 py-0.5 text-[11px] font-medium text-white/80">
                      <Briefcase className="size-3 text-[#d3fb52]" aria-hidden="true" />
                      {inv.proposedRole || "Member"}
                    </span>
                    {expiryLabel && (
                      <span
                        className={`inline-flex items-center gap-1 text-[11px] ${
                          inv.isExpired ? "text-red-300" : "text-amber-200/90"
                        }`}
                      >
                        <Clock className="size-3" aria-hidden="true" />
                        {expiryLabel}
                      </span>
                    )}
                  </div>

                  {inv.message && (
                    <p className="max-w-2xl text-xs leading-relaxed text-white/60">
                      &ldquo;{inv.message}&rdquo;
                    </p>
                  )}

                  <p className="font-mono text-[11px] text-white/40">
                    Sent {formatDateTime(inv.createdAt)}
                    {inv.respondedAt ? ` · Responded ${formatDateTime(inv.respondedAt)}` : ""}
                  </p>
                </div>

                <div className="flex shrink-0 flex-wrap items-center gap-2">
                  {isPending && !inv.isExpired && (
                    <Button
                      size="sm"
                      variant="outline"
                      isLoading={
                        cancelMutation.isPending &&
                        cancelMutation.variables === inv.invitationId
                      }
                      leftIcon={<XCircle className="size-3.5" aria-hidden="true" />}
                      onClick={() => setCancelTarget(inv)}
                    >
                      Cancel invite
                    </Button>
                  )}
                  {canReinvite && (
                    <Button
                      size="sm"
                      variant="outline"
                      leftIcon={<RotateCcw className="size-3.5" aria-hidden="true" />}
                      onClick={() => {
                        setReinviteTarget({
                          student: {
                            studentId: inv.studentId,
                            fullName: inv.studentName,
                            photoUrl: inv.studentPhotoUrl,
                            subtitle: [inv.studentFacultyName, inv.studentUniversityName]
                              .filter(Boolean)
                              .join(" · "),
                          },
                          role: inv.proposedRole || "Member",
                        });
                        setInviteModalOpen(true);
                      }}
                    >
                      Re-invite
                    </Button>
                  )}
                </div>
              </article>
            );
          })}
        </div>
      )}

      <InviteStudentModal
        open={inviteModalOpen}
        onClose={() => {
          setInviteModalOpen(false);
          setReinviteTarget(null);
        }}
        projectId={projectId}
        projectTitle={projectTitle}
        targetStudent={reinviteTarget?.student ?? null}
        defaultProposedRole={reinviteTarget?.role ?? "Member"}
      />

      <ConfirmDialog
        open={Boolean(cancelTarget)}
        onClose={() => setCancelTarget(null)}
        onConfirm={async () => {
          if (!cancelTarget) return;
          await cancelMutation.mutateAsync(cancelTarget.invitationId);
          setCancelTarget(null);
        }}
        title="Cancel pending invitation?"
        description={
          cancelTarget
            ? `Cancel the invitation sent to ${cancelTarget.studentName}? Their reserved seat will be released immediately and they will be notified.`
            : ""
        }
        confirmLabel="Cancel invitation"
        variant="danger"
        isLoading={cancelMutation.isPending}
      />
    </section>
  );
}
