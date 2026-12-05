/**
 * @date 2026-12-06
 * @purpose Creator-only Recommended Candidates tab powered by GET /api/v1/projects/{id}/recommendations with single invite, invited badge + cancel, and multi-select bulk invite bar.
 */
import { useQuery } from "@tanstack/react-query";
import { CheckSquare, MailPlus, Send, Sparkles, Square, Users, XCircle } from "lucide-react";
import { useEffect, useMemo, useState } from "react";
import { Link } from "react-router-dom";
import {
  PROJECT_STATUSES,
  projectsApi,
  type CandidateRecommendationDto,
  type ProjectStatus,
} from "@/api";
import {
  Avatar,
  Button,
  ConfirmDialog,
  EmptyState,
  ErrorBanner,
  Select,
  SkeletonCard,
  StatusPill,
} from "@/components/ui";
import { queryKeys } from "@/lib/queryKeys";
import { useCancelInvitationMutation } from "../hooks/useInvitationHooks";
import { BulkInviteModal, type BulkInviteCandidate } from "./BulkInviteModal";
import { InviteStudentModal, type InviteTargetStudent } from "./InviteStudentModal";

export interface ProjectRecommendedCandidatesTabProps {
  projectId: number;
  projectTitle?: string;
  projectStatus: ProjectStatus;
  teamSize: number;
  maxTeamSize: number;
  pendingInvitationCount?: number;
  hasRequiredSkills: boolean;
}

const MIN_MATCH_OPTIONS = [
  { value: 1, label: "Any match (1%+)" },
  { value: 25, label: "25%+ match" },
  { value: 50, label: "50%+ match" },
  { value: 75, label: "75%+ match" },
];

const MAX_RESULT_OPTIONS = [
  { value: 5, label: "Top 5" },
  { value: 10, label: "Top 10" },
  { value: 20, label: "Top 20" },
];

function ScoreMetricBar({
  label,
  value,
  emptyLabel,
}: {
  label: string;
  value: number;
  emptyLabel?: string;
}) {
  const clamped = Math.max(0, Math.min(100, value));
  return (
    <div className="space-y-1">
      <div className="flex items-center justify-between text-xs">
        <span className="text-white/55">{label}</span>
        <span className="font-semibold text-white/85">
          {emptyLabel ?? `${Math.round(clamped)}%`}
        </span>
      </div>
      <div className="h-1.5 overflow-hidden rounded-full bg-white/10">
        <div
          className="h-full rounded-full bg-[#d3fb52]"
          style={{ width: `${emptyLabel ? 0 : clamped}%` }}
        />
      </div>
    </div>
  );
}

function CandidateCard({
  candidate,
  isSelected,
  canSelectMore,
  openSeats,
  isCancelling,
  onToggleSelect,
  onInvite,
  onCancelInvite,
}: {
  candidate: CandidateRecommendationDto;
  isSelected: boolean;
  canSelectMore: boolean;
  openSeats: number;
  isCancelling: boolean;
  onToggleSelect: () => void;
  onInvite: () => void;
  onCancelInvite: () => void;
}) {
  const fullName = `${candidate.firstName} ${candidate.lastName}`;
  const isInvited = Boolean(candidate.hasPendingInvitation);
  const matchBadgeClass =
    candidate.matchPercentage >= 75
      ? "border-[#d3fb52]/40 bg-[#d3fb52]/15 text-[#d3fb52]"
      : candidate.matchPercentage >= 45
        ? "border-sky-400/35 bg-sky-400/15 text-sky-300"
        : "border-white/15 bg-white/8 text-white/80";

  return (
    <article
      className={`space-y-4 rounded-2xl border bg-[#1b1d26] p-5 transition-colors ${
        isSelected
          ? "border-[#d3fb52]/60 ring-1 ring-[#d3fb52]/30"
          : "border-white/10 hover:border-white/20"
      }`}
    >
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="flex min-w-0 items-start gap-3">
          {!isInvited && openSeats > 0 && (
            <button
              type="button"
              role="checkbox"
              aria-checked={isSelected}
              aria-label={`Select ${fullName} for bulk invite`}
              disabled={!isSelected && !canSelectMore}
              onClick={onToggleSelect}
              className="mt-1 inline-flex size-8 shrink-0 cursor-pointer items-center justify-center rounded-lg text-white/65 transition-colors hover:bg-white/10 hover:text-[#d3fb52] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52] disabled:cursor-not-allowed disabled:opacity-35"
            >
              {isSelected ? (
                <CheckSquare className="size-4 text-[#d3fb52]" aria-hidden="true" />
              ) : (
                <Square className="size-4" aria-hidden="true" />
              )}
            </button>
          )}
          <Link
            to={`/students/${candidate.studentId}`}
            className="flex min-w-0 items-center gap-3 transition-opacity hover:opacity-85"
          >
            <Avatar src={candidate.photoUrl ?? undefined} name={fullName} size="md" />
            <div className="min-w-0">
              <div className="flex flex-wrap items-center gap-2">
                <h3 className="truncate text-base font-semibold text-white">{fullName}</h3>
                {isInvited && <StatusPill status="Invited" />}
              </div>
              <p className="mt-0.5 text-xs text-white/55">
                {candidate.facultyName} · {candidate.universityName} · Year {candidate.academicYear}
              </p>
            </div>
          </Link>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <span
            className={`inline-flex items-center gap-1.5 rounded-full border px-3 py-1 text-xs font-bold ${matchBadgeClass}`}
          >
            <Sparkles className="size-3.5" aria-hidden="true" />
            {candidate.matchPercentage}% match
          </span>

          {isInvited && candidate.pendingInvitationId ? (
            <Button
              size="sm"
              variant="outline"
              isLoading={isCancelling}
              leftIcon={<XCircle className="size-3.5" aria-hidden="true" />}
              onClick={onCancelInvite}
            >
              Cancel invite
            </Button>
          ) : (
            <Button
              size="sm"
              variant="primary"
              disabled={openSeats <= 0}
              leftIcon={<MailPlus className="size-3.5" aria-hidden="true" />}
              onClick={onInvite}
            >
              Invite
            </Button>
          )}
        </div>
      </div>

      <div className="grid gap-3 rounded-xl bg-[#14151c] p-3.5 sm:grid-cols-3">
        <ScoreMetricBar label="Skill match" value={candidate.skillMatchScore} />
        <ScoreMetricBar
          label="Experience"
          value={candidate.experienceMatchScore}
          emptyLabel={candidate.experienceMatchScore <= 0 ? "Not required" : undefined}
        />
        <ScoreMetricBar label="Team contribution" value={candidate.teamContributionScore} />
      </div>

      <div className="space-y-2.5 text-xs">
        {candidate.filledGaps.length > 0 && (
          <div className="flex flex-wrap items-center gap-1.5">
            <span className="font-medium text-white/55">Fills team gaps:</span>
            {candidate.filledGaps.map((skill) => (
              <span
                key={`gap-${skill}`}
                className="rounded-full bg-[#d3fb52]/15 px-2.5 py-0.5 font-medium text-[#d3fb52]"
              >
                {skill}
              </span>
            ))}
          </div>
        )}

        {candidate.matchedSkills.length > 0 && (
          <div className="flex flex-wrap items-center gap-1.5">
            <span className="font-medium text-white/55">Matched skills:</span>
            {candidate.matchedSkills.map((skill) => (
              <span
                key={`match-${skill}`}
                className="rounded-full bg-emerald-500/15 px-2.5 py-0.5 text-emerald-300"
              >
                {skill}
              </span>
            ))}
          </div>
        )}

        {candidate.missingSkills.length > 0 && (
          <div className="flex flex-wrap items-center gap-1.5">
            <span className="font-medium text-white/55">Missing required:</span>
            {candidate.missingSkills.map((skill) => (
              <span
                key={`missing-${skill}`}
                className="rounded-full bg-white/6 px-2.5 py-0.5 text-white/50"
              >
                {skill}
              </span>
            ))}
          </div>
        )}

        {candidate.addedSkills.length > 0 && (
          <div className="flex flex-wrap items-center gap-1.5">
            <span className="font-medium text-white/55">Bonus skills for team:</span>
            {candidate.addedSkills.slice(0, 6).map((skill) => (
              <span
                key={`added-${skill}`}
                className="rounded-full bg-sky-400/12 px-2.5 py-0.5 text-sky-300"
              >
                {skill}
              </span>
            ))}
            {candidate.addedSkills.length > 6 && (
              <span className="text-white/45">+{candidate.addedSkills.length - 6} more</span>
            )}
          </div>
        )}
      </div>
    </article>
  );
}

export function ProjectRecommendedCandidatesTab({
  projectId,
  projectTitle,
  projectStatus,
  teamSize,
  maxTeamSize,
  pendingInvitationCount = 0,
  hasRequiredSkills,
}: ProjectRecommendedCandidatesTabProps) {
  const [minMatchPercentage, setMinMatchPercentage] = useState(1);
  const [maxResults, setMaxResults] = useState(10);
  const [includeInvited, setIncludeInvited] = useState(true);
  const [selectedIds, setSelectedIds] = useState<number[]>([]);
  const [singleInviteTarget, setSingleInviteTarget] = useState<InviteTargetStudent | null>(null);
  const [bulkModalOpen, setBulkModalOpen] = useState(false);
  const [cancelTarget, setCancelTarget] = useState<{
    invitationId: number;
    studentName: string;
  } | null>(null);

  const isRecruiting = projectStatus === PROJECT_STATUSES.Recruiting;
  const hasOpenSeats = teamSize < maxTeamSize;
  const unreservedSeats = Math.max(0, maxTeamSize - teamSize - pendingInvitationCount);
  const canFetch = isRecruiting && hasOpenSeats && hasRequiredSkills;

  const recommendationsQuery = useQuery({
    queryKey: queryKeys.projects.recommendations(
      projectId,
      includeInvited
        ? { maxResults, minMatchPercentage }
        : { maxResults, minMatchPercentage, includeInvited: false },
    ),
    queryFn: ({ signal }) =>
      projectsApi.getRecommendations(
        projectId,
        includeInvited
          ? { maxResults, minMatchPercentage }
          : { maxResults, minMatchPercentage, includeInvited: false },
        signal,
      ),
    enabled: canFetch,
  });

  const cancelMutation = useCancelInvitationMutation(projectId);
  const candidates = recommendationsQuery.data ?? [];

  // Drop selected IDs that became invited or left the visible result set.
  useEffect(() => {
    const eligible = new Set(
      candidates.filter((c) => !c.hasPendingInvitation).map((c) => c.studentId),
    );
    setSelectedIds((prev) => {
      const next = prev.filter((id) => eligible.has(id));
      return next.length === prev.length ? prev : next;
    });
  }, [candidates]);

  const selectedCandidates = useMemo<BulkInviteCandidate[]>(() => {
    const byId = new Map(candidates.map((c) => [c.studentId, c]));
    return selectedIds
      .map((id) => byId.get(id))
      .filter((c): c is CandidateRecommendationDto => Boolean(c))
      .map((c) => ({
        studentId: c.studentId,
        fullName: `${c.firstName} ${c.lastName}`,
        photoUrl: c.photoUrl,
        matchPercentage: c.matchPercentage,
      }));
  }, [candidates, selectedIds]);

  const toggleSelect = (studentId: number) => {
    setSelectedIds((prev) => {
      if (prev.includes(studentId)) {
        return prev.filter((id) => id !== studentId);
      }
      if (prev.length >= unreservedSeats) {
        return prev;
      }
      return [...prev, studentId];
    });
  };

  return (
    <section className="space-y-4">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h2 className="text-xl font-semibold text-white">Recommended candidates</h2>
          <p className="mt-1 text-sm text-white/50">
            Ranked by skill proficiency fit, required experience, and how well each student fills current team gaps.
          </p>
        </div>
        {canFetch && (
          <div className="flex flex-wrap items-end gap-3">
            <label className="inline-flex h-10 cursor-pointer items-center gap-2 rounded-xl border border-white/10 bg-[#1b1d26] px-3 text-xs font-medium text-white/80">
              <input
                type="checkbox"
                checked={!includeInvited}
                onChange={(e) => setIncludeInvited(!e.target.checked)}
                className="accent-[#d3fb52]"
              />
              Hide invited
            </label>
            <Select
              label="Minimum match"
              value={minMatchPercentage}
              options={MIN_MATCH_OPTIONS}
              onChange={(event) => setMinMatchPercentage(Number(event.target.value))}
            />
            <Select
              label="Results"
              value={maxResults}
              options={MAX_RESULT_OPTIONS}
              onChange={(event) => setMaxResults(Number(event.target.value))}
            />
          </div>
        )}
      </div>

      {canFetch && pendingInvitationCount > 0 && (
        <div className="flex flex-wrap items-center justify-between gap-2 rounded-xl border border-white/10 bg-[#1b1d26] px-4 py-2.5 text-xs text-white/70">
          <span>
            <strong className="text-amber-300">{pendingInvitationCount}</strong>{" "}
            {pendingInvitationCount === 1 ? "seat is" : "seats are"} currently reserved by pending invitations.
          </span>
          <span className="font-mono font-semibold text-[#d3fb52] tabular-nums">
            {unreservedSeats} unreserved {unreservedSeats === 1 ? "seat" : "seats"} left
          </span>
        </div>
      )}

      {!isRecruiting && (
        <EmptyState
          icon={<Users className="size-6" />}
          title="Recruitment is closed"
          description="Set the project status back to Recruiting to discover matching candidate teammates."
        />
      )}

      {isRecruiting && !hasOpenSeats && (
        <EmptyState
          icon={<Users className="size-6" />}
          title="Team is at full capacity"
          description={`All ${maxTeamSize} team seats are filled. Increase the maximum team size to recruit more candidates.`}
        />
      )}

      {isRecruiting && hasOpenSeats && !hasRequiredSkills && (
        <EmptyState
          icon={<Sparkles className="size-6" />}
          title="Add required skills first"
          description="Define at least one required skill on the Overview & Skills tab so the compatibility engine can rank candidates."
        />
      )}

      {canFetch && recommendationsQuery.isLoading && (
        <div className="grid gap-4">
          <SkeletonCard />
          <SkeletonCard />
        </div>
      )}

      {canFetch && recommendationsQuery.isError && (
        <ErrorBanner
          error={recommendationsQuery.error}
          onRetry={() => void recommendationsQuery.refetch()}
        />
      )}

      {canFetch && !recommendationsQuery.isLoading && !recommendationsQuery.isError && (
        <>
          {candidates.length > 0 ? (
            <div className="grid gap-4">
              {candidates.map((candidate) => (
                <CandidateCard
                  key={candidate.studentId}
                  candidate={candidate}
                  isSelected={selectedIds.includes(candidate.studentId)}
                  canSelectMore={selectedIds.length < unreservedSeats}
                  openSeats={unreservedSeats}
                  isCancelling={
                    cancelMutation.isPending &&
                    cancelMutation.variables === candidate.pendingInvitationId
                  }
                  onToggleSelect={() => toggleSelect(candidate.studentId)}
                  onInvite={() =>
                    setSingleInviteTarget({
                      studentId: candidate.studentId,
                      fullName: `${candidate.firstName} ${candidate.lastName}`,
                      subtitle: `${candidate.facultyName} · ${candidate.universityName} · ${candidate.matchPercentage}% match`,
                      photoUrl: candidate.photoUrl,
                    })
                  }
                  onCancelInvite={() => {
                    if (!candidate.pendingInvitationId) return;
                    setCancelTarget({
                      invitationId: candidate.pendingInvitationId,
                      studentName: `${candidate.firstName} ${candidate.lastName}`,
                    });
                  }}
                />
              ))}
            </div>
          ) : (
            <EmptyState
              icon={<Sparkles className="size-6" />}
              title="No matching candidates found"
              description="Try lowering the minimum match filter, showing already-invited candidates, or adjusting required skill levels."
            />
          )}
        </>
      )}

      {/* Sticky Bulk Invite Action Bar */}
      {selectedCandidates.length > 0 && (
        <div
          role="region"
          aria-label="Bulk invite selection bar"
          className="sticky bottom-4 z-30 flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-[#d3fb52]/45 bg-[#14151c]/95 px-4 py-3 shadow-[0_20px_50px_-10px_rgba(0,0,0,0.85)] backdrop-blur-md sm:px-5"
        >
          <div className="flex flex-wrap items-center gap-2 text-xs sm:text-sm">
            <span className="inline-flex size-6 items-center justify-center rounded-full bg-[#d3fb52] font-mono text-xs font-bold text-[#14151c] tabular-nums">
              {selectedCandidates.length}
            </span>
            <span className="font-semibold text-white">
              {selectedCandidates.length === 1 ? "candidate" : "candidates"} selected
            </span>
            <span className="text-white/50">
              (cap: {unreservedSeats} open {unreservedSeats === 1 ? "seat" : "seats"})
            </span>
          </div>

          <div className="flex items-center gap-2">
            <Button size="sm" variant="ghost" onClick={() => setSelectedIds([])}>
              Clear
            </Button>
            <Button
              size="sm"
              variant="primary"
              leftIcon={<Send className="size-3.5" aria-hidden="true" />}
              onClick={() => setBulkModalOpen(true)}
            >
              Bulk invite ({selectedCandidates.length})
            </Button>
          </div>
        </div>
      )}

      <InviteStudentModal
        open={Boolean(singleInviteTarget)}
        onClose={() => setSingleInviteTarget(null)}
        projectId={projectId}
        projectTitle={projectTitle}
        targetStudent={singleInviteTarget}
      />

      <BulkInviteModal
        open={bulkModalOpen}
        onClose={() => setBulkModalOpen(false)}
        projectId={projectId}
        projectTitle={projectTitle}
        teamSize={teamSize}
        maxTeamSize={maxTeamSize}
        pendingInvitationCount={pendingInvitationCount}
        candidates={selectedCandidates}
        onRemoveCandidate={(id) => setSelectedIds((prev) => prev.filter((item) => item !== id))}
        onSuccess={() => setSelectedIds([])}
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
            ? `Cancel the pending invitation sent to ${cancelTarget.studentName}? Their reserved seat will be released immediately.`
            : ""
        }
        confirmLabel="Cancel invitation"
        variant="danger"
        isLoading={cancelMutation.isPending}
      />
    </section>
  );
}
