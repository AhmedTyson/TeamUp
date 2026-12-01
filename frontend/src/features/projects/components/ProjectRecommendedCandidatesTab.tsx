/**
 * @date 2026-12-01
 * @purpose Creator-only Recommended Candidates tab powered by GET /api/v1/projects/{id}/recommendations (50/20/30 compatibility breakdown and team gap highlights).
 */
import { useQuery } from "@tanstack/react-query";
import { Sparkles, Users } from "lucide-react";
import { useState } from "react";
import { Link } from "react-router-dom";
import {
  PROJECT_STATUSES,
  projectsApi,
  type CandidateRecommendationDto,
  type ProjectStatus,
} from "@/api";
import { Avatar, EmptyState, ErrorBanner, Select } from "@/components/ui";
import { queryKeys } from "@/lib/queryKeys";

export interface ProjectRecommendedCandidatesTabProps {
  projectId: number;
  projectStatus: ProjectStatus;
  teamSize: number;
  maxTeamSize: number;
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

function CandidateCard({ candidate }: { candidate: CandidateRecommendationDto }) {
  const fullName = `${candidate.firstName} ${candidate.lastName}`;
  const matchBadgeClass =
    candidate.matchPercentage >= 75
      ? "border-[#d3fb52]/40 bg-[#d3fb52]/15 text-[#d3fb52]"
      : candidate.matchPercentage >= 45
        ? "border-sky-400/35 bg-sky-400/15 text-sky-300"
        : "border-white/15 bg-white/8 text-white/80";

  return (
    <article className="space-y-4 rounded-2xl border border-white/10 bg-[#1b1d26] p-5">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <Link
          to={`/students/${candidate.studentId}`}
          className="flex items-center gap-3 transition-opacity hover:opacity-85"
        >
          <Avatar
            src={candidate.photoUrl ?? undefined}
            name={fullName}
            size="md"
          />
          <div>
            <h3 className="text-base font-semibold text-white">{fullName}</h3>
            <p className="mt-0.5 text-xs text-white/55">
              {candidate.facultyName} · {candidate.universityName} · Year {candidate.academicYear}
            </p>
          </div>
        </Link>
        <span
          className={`inline-flex items-center gap-1.5 rounded-full border px-3 py-1 text-xs font-bold ${matchBadgeClass}`}
        >
          <Sparkles className="size-3.5" aria-hidden="true" />
          {candidate.matchPercentage}% match
        </span>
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
  projectStatus,
  teamSize,
  maxTeamSize,
  hasRequiredSkills,
}: ProjectRecommendedCandidatesTabProps) {
  const [minMatchPercentage, setMinMatchPercentage] = useState(1);
  const [maxResults, setMaxResults] = useState(10);

  const isRecruiting = projectStatus === PROJECT_STATUSES.Recruiting;
  const hasOpenSeats = teamSize < maxTeamSize;
  const canFetch = isRecruiting && hasOpenSeats && hasRequiredSkills;

  const recommendationsQuery = useQuery({
    queryKey: queryKeys.projects.recommendations(projectId, { maxResults, minMatchPercentage }),
    queryFn: ({ signal }) =>
      projectsApi.getRecommendations(projectId, { maxResults, minMatchPercentage }, signal),
    enabled: canFetch,
  });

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
        <p role="status" className="py-8 text-center text-sm text-white/60">
          Finding compatible candidates…
        </p>
      )}

      {canFetch && recommendationsQuery.isError && (
        <ErrorBanner
          error={recommendationsQuery.error}
          onRetry={() => void recommendationsQuery.refetch()}
        />
      )}

      {canFetch && !recommendationsQuery.isLoading && !recommendationsQuery.isError && (
        <>
          {(recommendationsQuery.data ?? []).length > 0 ? (
            <div className="grid gap-4">
              {(recommendationsQuery.data ?? []).map((candidate) => (
                <CandidateCard key={candidate.studentId} candidate={candidate} />
              ))}
            </div>
          ) : (
            <EmptyState
              icon={<Sparkles className="size-6" />}
              title="No matching candidates found"
              description="Try lowering the minimum match filter or adjusting required skill levels."
            />
          )}
        </>
      )}
    </section>
  );
}
