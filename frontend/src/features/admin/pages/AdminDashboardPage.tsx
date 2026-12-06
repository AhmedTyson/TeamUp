/**
 * @date 2026-12-06
 * @purpose PlatformAdmin Executive Overview Dashboard with full 8-entity archive counts, squad & invitation funnel analytics, recent audit preview, live refresh, and instant PDF report export.
 */
import {
  Archive,
  ArrowRight,
  Award,
  Building2,
  CalendarDays,
  ClipboardList,
  Download,
  ExternalLink,
  FolderKanban,
  GraduationCap,
  Inbox,
  MailOpen,
  RefreshCw,
  ShieldCheck,
  Sparkles,
  Users,
} from "lucide-react";
import { useState } from "react";
import { Link } from "react-router-dom";
import { toast } from "sonner";
import { adminApi } from "@/api";
import {
  Badge,
  Button,
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
  EmptyState,
  ErrorBanner,
  Pagination,
  Skeleton,
  SkeletonCard,
  UniversityLogo,
} from "@/components/ui";
import { cn } from "@/lib/cn";
import { triggerBlobDownload } from "@/lib/downloadFile";
import { formatDateTime } from "@/lib/formatters";
import { isSafeHttpUrl } from "@/lib/urlValidation";
import { AdminConsoleLayout } from "../components/AdminConsoleLayout";
import {
  useAdminDashboardQuery,
  useAuditLogsQuery,
  useUniversitiesListQuery,
} from "../hooks/useAdminHooks";

const ROLE_CONFIG = [
  { name: "Student", barColor: "bg-[#d3fb52]" },
  { name: "OrgAdmin", barColor: "bg-sky-400" },
  { name: "PlatformAdmin", barColor: "bg-emerald-400" },
] as const;

export function AdminDashboardPage() {
  const [uniPage, setUniPage] = useState(1);
  const [isDownloadingPdf, setIsDownloadingPdf] = useState(false);

  const dashboardQuery = useAdminDashboardQuery();
  const universitiesQuery = useUniversitiesListQuery({ page: uniPage, pageSize: 5 });
  const recentAuditQuery = useAuditLogsQuery({ page: 1, pageSize: 5 });

  const stats = dashboardQuery.data;
  const universities = universitiesQuery.data?.items ?? [];

  const totalRolesCount = stats
    ? Object.values(stats.roleDistribution).reduce((sum, count) => sum + count, 0)
    : 0;

  const archiveBreakdown = stats
    ? [
        { label: "Students", type: "student", count: stats.softDeletedStudentsCount },
        { label: "Universities", type: "university", count: stats.softDeletedUniversitiesCount },
        { label: "Faculties", type: "faculty", count: stats.softDeletedFacultiesCount },
        { label: "Skills", type: "skill", count: stats.softDeletedSkillsCount ?? 0 },
        { label: "Projects", type: "project", count: stats.softDeletedProjectsCount ?? 0 },
        {
          label: "Organizations",
          type: "organization",
          count: stats.softDeletedOrganizationsCount ?? 0,
        },
        { label: "Events", type: "event", count: stats.softDeletedEventsCount ?? 0 },
        { label: "Badges", type: "badge", count: stats.softDeletedBadgesCount ?? 0 },
      ]
    : [];

  const totalArchived = archiveBreakdown.reduce((sum, item) => sum + item.count, 0);
  const pendingOrgReqs = stats?.pendingOrganizationRequestsCount ?? 0;
  const pendingInvites = stats?.pendingProjectInvitationsCount ?? 0;
  const acceptedInvites = stats?.acceptedProjectInvitationsCount ?? 0;
  const inviteAcceptPct = stats?.invitationAcceptanceRatePercent ?? 0;
  const verifiedStudentsCount = Math.max(
    0,
    (stats?.activeStudentsCount ?? 0) - (stats?.unverifiedStudentsCount ?? 0),
  );
  const verifiedPct =
    stats && stats.activeStudentsCount > 0
      ? Math.round((verifiedStudentsCount / stats.activeStudentsCount) * 100)
      : 0;

  const handleRefresh = () => {
    void Promise.all([
      dashboardQuery.refetch(),
      universitiesQuery.refetch(),
      recentAuditQuery.refetch(),
    ]);
  };

  const handleQuickPdf = async () => {
    setIsDownloadingPdf(true);
    try {
      const { blob, fileName } = await adminApi.downloadPlatformSummaryPdf();
      triggerBlobDownload(blob, fileName);
      toast.success(`Downloaded ${fileName}`);
    } catch (err: unknown) {
      toast.error(err instanceof Error ? err.message : "Could not export governance PDF.");
    } finally {
      setIsDownloadingPdf(false);
    }
  };

  return (
    <AdminConsoleLayout
      title="Platform Overview"
      description="Monitor campus enrollment, squad invitations, partner universities, faculty directories, and account roles."
      actions={
        <>
          <Button
            size="sm"
            variant="outline"
            onClick={handleRefresh}
            disabled={dashboardQuery.isFetching}
            leftIcon={
              <RefreshCw
                className={cn("size-3.5", dashboardQuery.isFetching && "animate-spin text-[#d3fb52]")}
                aria-hidden="true"
              />
            }
          >
            Refresh
          </Button>
          <Button
            size="sm"
            variant="secondary"
            isLoading={isDownloadingPdf}
            onClick={() => void handleQuickPdf()}
            leftIcon={<Download className="size-3.5" aria-hidden="true" />}
          >
            Export PDF
          </Button>
          <Link
            to="/admin/audit-logs"
            className="inline-flex h-9 items-center gap-2 rounded-xl border border-white/12 bg-[#1b1d26] px-3.5 text-xs font-semibold text-white transition-colors hover:border-[#d3fb52]/40 hover:text-[#d3fb52] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
          >
            <ClipboardList className="size-4" aria-hidden="true" />
            View Activity Log
          </Link>
        </>
      }
    >
      {dashboardQuery.isError && (
        <ErrorBanner
          error={dashboardQuery.error}
          onRetry={() => {
            void dashboardQuery.refetch();
          }}
        />
      )}

      {dashboardQuery.isPending ? (
        <div className="space-y-6" role="status" aria-label="Loading platform metrics">
          <Skeleton className="h-44 w-full rounded-3xl" />
          <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
            <SkeletonCard />
            <SkeletonCard />
            <SkeletonCard />
            <SkeletonCard />
          </div>
          <div className="grid gap-6 lg:grid-cols-12">
            <div className="lg:col-span-7">
              <SkeletonCard />
            </div>
            <div className="lg:col-span-5">
              <SkeletonCard />
            </div>
          </div>
        </div>
      ) : (
        stats && (
          <>
            {/* Executive Campus Network Banner */}
            <section
              aria-label="Campus network summary"
              className="teamup-hero-bg relative overflow-hidden rounded-3xl border border-white/10 p-6 shadow-xl sm:p-7"
            >
              <div className="flex flex-col justify-between gap-6 lg:flex-row lg:items-center">
                <div className="space-y-3">
                  <div className="flex flex-wrap items-center gap-2.5">
                    {universities.length > 0 && (
                      <div className="flex -space-x-2">
                        {universities.slice(0, 4).map((uni) => (
                          <UniversityLogo
                            key={uni.universityId}
                            name={uni.name}
                            logoUrl={uni.logoUrl}
                            size="sm"
                            className="ring-2 ring-[#14151c]"
                          />
                        ))}
                      </div>
                    )}
                    <span className="rounded-full border border-[#d3fb52]/35 bg-[#d3fb52]/15 px-3 py-1 text-xs font-semibold text-[#d3fb52]">
                      Egyptian Campus Network
                    </span>
                  </div>
                  <h2
                    className="text-2xl font-bold tracking-tight text-white sm:text-3xl"
                    style={{ fontFamily: "var(--font-heading)" }}
                  >
                    Academic &amp; Student Operations at a Glance
                  </h2>
                  <p className="max-w-xl text-sm leading-relaxed text-white/80">
                    Manage accredited partner universities, moderate project invitations, audit
                    governance actions, and coordinate campus leadership from one workspace.
                  </p>
                </div>

                <div className="flex flex-wrap items-center gap-2.5">
                  <Link
                    to="/admin/organization-requests"
                    className="inline-flex h-10 items-center gap-2 rounded-xl bg-[#d3fb52] px-4 text-sm font-semibold text-[#14151c] transition-colors hover:bg-[#deff6e] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
                  >
                    <Inbox className="size-4" aria-hidden="true" />
                    Org Requests ({pendingOrgReqs})
                  </Link>
                  <Link
                    to="/admin/invitations"
                    className="inline-flex h-10 items-center gap-2 rounded-xl border border-white/20 bg-black/25 px-4 text-sm font-semibold text-white transition-colors hover:border-[#d3fb52]/50 hover:text-[#d3fb52] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
                  >
                    <MailOpen className="size-4" aria-hidden="true" />
                    Invitations ({pendingInvites})
                  </Link>
                  <Link
                    to="/admin/catalog"
                    className="inline-flex h-10 items-center gap-2 rounded-xl border border-white/20 bg-black/25 px-4 text-sm font-semibold text-white transition-colors hover:border-[#d3fb52]/50 hover:text-[#d3fb52] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
                  >
                    Manage Universities
                    <ArrowRight className="size-4" aria-hidden="true" />
                  </Link>
                </div>
              </div>
            </section>

            {/* Primary KPI Cards */}
            <section
              aria-label="Active entity metrics"
              className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4"
            >
              <Card className="transition-colors hover:border-[#d3fb52]/35">
                <CardHeader>
                  <div className="flex items-center justify-between">
                    <CardDescription>Pending Org Requests</CardDescription>
                    <div
                      className={cn(
                        "flex size-8 items-center justify-center rounded-xl",
                        pendingOrgReqs > 0
                          ? "bg-amber-500/15 text-amber-300"
                          : "bg-white/8 text-white/60",
                      )}
                    >
                      <Inbox className="size-4" aria-hidden="true" />
                    </div>
                  </div>
                  <div className="flex items-baseline justify-between gap-2 pt-1">
                    <CardTitle className="text-3xl font-bold tabular-nums">
                      {pendingOrgReqs}
                    </CardTitle>
                    <Badge variant={pendingOrgReqs > 0 ? "warning" : "default"} size="sm">
                      {pendingOrgReqs > 0 ? "Awaiting review" : "All clear"}
                    </Badge>
                  </div>
                </CardHeader>
                <CardContent>
                  <Link
                    to="/admin/organization-requests"
                    className="inline-flex items-center gap-1.5 rounded text-xs font-semibold text-[#d3fb52] no-underline transition-colors hover:text-[#e6ff8a] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
                  >
                    Review &amp; promote founders{" "}
                    <ArrowRight className="size-3.5" aria-hidden="true" />
                  </Link>
                </CardContent>
              </Card>

              <Card className="transition-colors hover:border-[#d3fb52]/35">
                <CardHeader>
                  <div className="flex items-center justify-between">
                    <CardDescription>Active Students</CardDescription>
                    <div className="flex size-8 items-center justify-center rounded-xl bg-[#d3fb52]/15 text-[#d3fb52]">
                      <Users className="size-4" aria-hidden="true" />
                    </div>
                  </div>
                  <div className="flex items-baseline justify-between gap-2 pt-1">
                    <CardTitle className="text-3xl font-bold tabular-nums">
                      {stats.activeStudentsCount}
                    </CardTitle>
                    <Badge variant="success" size="sm">
                      {stats.softDeletedStudentsCount} archived
                    </Badge>
                  </div>
                </CardHeader>
                <CardContent>
                  <Link
                    to="/admin/roles"
                    className="inline-flex items-center gap-1.5 rounded text-xs font-semibold text-[#d3fb52] no-underline transition-colors hover:text-[#e6ff8a] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
                  >
                    Manage student roles <ArrowRight className="size-3.5" aria-hidden="true" />
                  </Link>
                </CardContent>
              </Card>

              <Card className="transition-colors hover:border-emerald-400/35">
                <CardHeader>
                  <div className="flex items-center justify-between">
                    <CardDescription>Partner Universities</CardDescription>
                    <div className="flex size-8 items-center justify-center rounded-xl bg-emerald-500/15 text-emerald-300">
                      <Building2 className="size-4" aria-hidden="true" />
                    </div>
                  </div>
                  <div className="flex items-baseline justify-between gap-2 pt-1">
                    <CardTitle className="text-3xl font-bold tabular-nums">
                      {stats.activeUniversitiesCount}
                    </CardTitle>
                    {universities.length > 0 ? (
                      <div className="flex -space-x-1.5">
                        {universities.slice(0, 3).map((uni) => (
                          <UniversityLogo
                            key={uni.universityId}
                            name={uni.name}
                            logoUrl={uni.logoUrl}
                            size="sm"
                            className="size-6 rounded-md ring-1 ring-[#1b1d26]"
                          />
                        ))}
                      </div>
                    ) : (
                      <Badge variant="default" size="sm">
                        {stats.softDeletedUniversitiesCount} archived
                      </Badge>
                    )}
                  </div>
                </CardHeader>
                <CardContent>
                  <Link
                    to="/admin/catalog"
                    className="inline-flex items-center gap-1.5 rounded text-xs font-semibold text-[#d3fb52] no-underline transition-colors hover:text-[#e6ff8a] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
                  >
                    Open university catalog <ArrowRight className="size-3.5" aria-hidden="true" />
                  </Link>
                </CardContent>
              </Card>

              <Card className="transition-colors hover:border-sky-400/35">
                <CardHeader>
                  <div className="flex items-center justify-between">
                    <CardDescription>Accredited Faculties</CardDescription>
                    <div className="flex size-8 items-center justify-center rounded-xl bg-sky-500/15 text-sky-300">
                      <GraduationCap className="size-4" aria-hidden="true" />
                    </div>
                  </div>
                  <div className="flex items-baseline justify-between gap-2 pt-1">
                    <CardTitle className="text-3xl font-bold tabular-nums">
                      {stats.activeFacultiesCount}
                    </CardTitle>
                    <Badge variant="info" size="sm">
                      {stats.softDeletedFacultiesCount} archived
                    </Badge>
                  </div>
                </CardHeader>
                <CardContent>
                  <Link
                    to="/admin/catalog"
                    className="inline-flex items-center gap-1.5 rounded text-xs font-semibold text-[#d3fb52] no-underline transition-colors hover:text-[#e6ff8a] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
                  >
                    Inspect faculties <ArrowRight className="size-3.5" aria-hidden="true" />
                  </Link>
                </CardContent>
              </Card>
            </section>

            {/* Secondary Ecosystem & Invitations Strip */}
            <section
              aria-label="Platform ecosystem metrics"
              className="grid grid-cols-2 gap-3 sm:grid-cols-3 xl:grid-cols-6"
            >
              {[
                {
                  label: "Active Projects",
                  value: stats.activeProjectsCount ?? 0,
                  sub: `${stats.recruitingProjectsCount ?? 0} recruiting`,
                  icon: FolderKanban,
                  to: "/projects",
                },
                {
                  label: "Organizations",
                  value: stats.activeOrganizationsCount ?? 0,
                  sub: "Campus chapters",
                  icon: Building2,
                  to: "/organizations",
                },
                {
                  label: "Events",
                  value: stats.activeEventsCount ?? 0,
                  sub: "Active catalog",
                  icon: CalendarDays,
                  to: "/events",
                },
                {
                  label: "Master Skills",
                  value: stats.activeSkillsCount ?? 0,
                  sub: "Proficiency tags",
                  icon: Sparkles,
                  to: "/skills",
                },
                {
                  label: "Active Badges",
                  value: stats.activeBadgesCount ?? 0,
                  sub: "Gamification",
                  icon: Award,
                  to: "/admin/gamification",
                },
                {
                  label: "Audit Logs",
                  value: stats.totalAuditLogsCount ?? 0,
                  sub: "Immutable ledger",
                  icon: ShieldCheck,
                  to: "/admin/audit-logs",
                },
              ].map((kpi) => {
                const Icon = kpi.icon;
                return (
                  <Link
                    key={kpi.label}
                    to={kpi.to}
                    className="rounded-2xl border border-white/[0.08] bg-[#1b1d26] p-4 transition-colors hover:border-[#d3fb52]/35 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
                  >
                    <div className="flex items-center justify-between text-[#9ca3af]">
                      <span className="truncate text-[11px] font-medium">{kpi.label}</span>
                      <Icon className="size-3.5 shrink-0 text-[#d3fb52]" aria-hidden="true" />
                    </div>
                    <p className="mt-1.5 font-mono text-2xl font-bold text-white tabular-nums">
                      {kpi.value}
                    </p>
                    <p className="mt-0.5 truncate text-[11px] text-white/45">{kpi.sub}</p>
                  </Link>
                );
              })}
            </section>

            {/* Partner Universities + Recent Audit vs Funnel / Roles / 8-Entity Archive */}
            <section
              aria-label="Partner universities and analytics"
              className="grid gap-6 lg:grid-cols-12"
            >
              <div className="min-w-0 space-y-6 lg:col-span-7">
                <Card>
                  <CardHeader className="flex flex-row items-center justify-between gap-2">
                    <div>
                      <CardTitle>Partner Universities</CardTitle>
                      <CardDescription>
                        Accredited campuses available for student registration and clubs.
                      </CardDescription>
                    </div>
                    <Link
                      to="/admin/catalog"
                      className="shrink-0 rounded text-xs font-semibold text-[#d3fb52] no-underline transition-colors hover:text-[#e6ff8a] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
                    >
                      View all →
                    </Link>
                  </CardHeader>
                  <CardContent className="space-y-3">
                    {universitiesQuery.isPending ? (
                      <div className="space-y-2.5">
                        <Skeleton className="h-16 w-full rounded-2xl" />
                        <Skeleton className="h-16 w-full rounded-2xl" />
                      </div>
                    ) : universitiesQuery.isError ? (
                      <ErrorBanner
                        error={universitiesQuery.error}
                        onRetry={() => void universitiesQuery.refetch()}
                      />
                    ) : universities.length === 0 ? (
                      <EmptyState
                        icon={<Building2 className="size-5" />}
                        title="No partner universities yet"
                        description="Add the first accredited campus in Academic Catalog."
                      />
                    ) : (
                      universities.map((uni) => (
                        <div
                          key={uni.universityId}
                          className="flex flex-col justify-between gap-3 rounded-2xl border border-white/[0.08] bg-[#14151c]/80 p-3.5 transition-colors hover:border-[#d3fb52]/30 sm:flex-row sm:items-center"
                        >
                          <div className="flex min-w-0 items-center gap-3.5">
                            <UniversityLogo name={uni.name} logoUrl={uni.logoUrl} size="md" />
                            <div className="min-w-0 space-y-0.5">
                              <p className="truncate text-sm font-semibold text-white">
                                {uni.name}
                              </p>
                              <p className="text-xs text-[#9ca3af]">
                                {uni.city}, {uni.country}
                              </p>
                            </div>
                          </div>

                          <div className="flex flex-wrap items-center gap-2 sm:shrink-0">
                            <Badge variant="default" size="sm">
                              {uni.facultyCount}{" "}
                              {uni.facultyCount === 1 ? "faculty" : "faculties"}
                            </Badge>
                            {uni.website && isSafeHttpUrl(uni.website) && (
                              <a
                                href={uni.website}
                                target="_blank"
                                rel="noopener noreferrer"
                                className="inline-flex items-center gap-1 rounded-lg border border-white/10 bg-[#1b1d26] px-2.5 py-1 text-xs font-medium text-white/80 transition-colors hover:border-[#d3fb52]/40 hover:text-[#d3fb52] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
                              >
                                Website
                                <ExternalLink className="size-3" aria-hidden="true" />
                              </a>
                            )}
                          </div>
                        </div>
                      ))
                    )}

                    {universitiesQuery.data && universitiesQuery.data.totalPages > 1 && (
                      <Pagination
                        page={universitiesQuery.data.page}
                        totalPages={universitiesQuery.data.totalPages}
                        totalCount={universitiesQuery.data.totalCount}
                        pageSize={universitiesQuery.data.pageSize}
                        onPageChange={setUniPage}
                      />
                    )}
                  </CardContent>
                </Card>

                {/* Recent Audit Activity Preview */}
                <Card>
                  <CardHeader className="flex flex-row items-center justify-between gap-2">
                    <div>
                      <CardTitle>Recent Governance Activity</CardTitle>
                      <CardDescription>
                        Latest immutable audit trail entries across roles, restores, and moderation.
                      </CardDescription>
                    </div>
                    <Link
                      to="/admin/audit-logs"
                      className="shrink-0 rounded text-xs font-semibold text-[#d3fb52] no-underline hover:text-[#e6ff8a] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
                    >
                      Inspect ledger →
                    </Link>
                  </CardHeader>
                  <CardContent className="space-y-2">
                    {recentAuditQuery.isPending ? (
                      <Skeleton className="h-28 w-full rounded-xl" />
                    ) : (recentAuditQuery.data?.items ?? []).length === 0 ? (
                      <p className="rounded-xl border border-dashed border-white/12 px-4 py-5 text-center text-xs text-white/50">
                        No audit events recorded yet.
                      </p>
                    ) : (
                      (recentAuditQuery.data?.items ?? []).map((entry) => (
                        <div
                          key={entry.auditLogId}
                          className="flex flex-wrap items-center justify-between gap-2 rounded-xl border border-white/[0.07] bg-[#14151c]/80 px-3.5 py-2.5 text-xs"
                        >
                          <div className="flex min-w-0 flex-wrap items-center gap-2">
                            <Badge variant="accent" size="sm" className="max-w-full truncate">
                              {entry.action}
                            </Badge>
                            <span className="min-w-0 truncate font-medium text-white">
                              {entry.entityType} #{entry.entityId}
                            </span>
                            <span className="hidden truncate text-white/50 sm:inline">
                              · {entry.actorEmail ?? "System"}
                            </span>
                          </div>
                          <span className="font-mono text-[11px] text-white/45 tabular-nums">
                            {formatDateTime(entry.occurredAt)}
                          </span>
                        </div>
                      ))
                    )}
                  </CardContent>
                </Card>
              </div>

              <div className="min-w-0 space-y-6 lg:col-span-5">
                {/* Recruitment & Verification Health Funnel */}
                <Card>
                  <CardHeader className="flex flex-row items-center justify-between gap-2">
                    <div>
                      <CardTitle>Health &amp; Invitations Funnel</CardTitle>
                      <CardDescription>
                        Verified identity ratio and direct squad proposal conversion.
                      </CardDescription>
                    </div>
                    <Link
                      to="/admin/invitations"
                      className="shrink-0 text-xs font-semibold text-[#d3fb52] hover:text-[#e6ff8a]"
                    >
                      Moderate →
                    </Link>
                  </CardHeader>
                  <CardContent className="space-y-4">
                    <div className="space-y-1.5">
                      <div className="flex items-center justify-between text-xs">
                        <span className="font-semibold text-white">Verified Campus Emails</span>
                        <span className="font-mono text-[#9ca3af] tabular-nums">
                          {verifiedStudentsCount}/{stats.activeStudentsCount} ({verifiedPct}%)
                        </span>
                      </div>
                      <div className="h-2.5 overflow-hidden rounded-full bg-[#14151c]">
                        <div
                          className="h-full rounded-full bg-emerald-400 transition-all"
                          style={{ width: `${verifiedPct}%` }}
                        />
                      </div>
                    </div>

                    <div className="space-y-1.5">
                      <div className="flex items-center justify-between text-xs">
                        <span className="font-semibold text-white">Invitation Acceptance Rate</span>
                        <span className="font-mono text-[#d3fb52] tabular-nums">
                          {inviteAcceptPct}% ({acceptedInvites} accepted)
                        </span>
                      </div>
                      <div className="h-2.5 overflow-hidden rounded-full bg-[#14151c]">
                        <div
                          className="h-full rounded-full bg-[#d3fb52] transition-all"
                          style={{ width: `${Math.min(100, Math.max(0, inviteAcceptPct))}%` }}
                        />
                      </div>
                    </div>

                    <div className="grid grid-cols-2 gap-2.5 pt-1 text-xs">
                      <div className="rounded-xl border border-white/[0.08] bg-[#14151c] p-3">
                        <p className="text-[11px] text-[#9ca3af]">Pending Invitations</p>
                        <p className="mt-1 font-mono text-lg font-bold text-amber-300 tabular-nums">
                          {pendingInvites}
                        </p>
                      </div>
                      <div className="rounded-xl border border-white/[0.08] bg-[#14151c] p-3">
                        <p className="text-[11px] text-[#9ca3af]">Pending Squad Apps</p>
                        <p className="mt-1 font-mono text-lg font-bold text-sky-300 tabular-nums">
                          {stats.pendingProjectApplicationsCount ?? 0}
                        </p>
                      </div>
                    </div>
                  </CardContent>
                </Card>

                {/* Role Distribution */}
                <Card>
                  <CardHeader>
                    <CardTitle>Role Distribution</CardTitle>
                    <CardDescription>
                      Account permissions across {totalRolesCount} active member(s).
                    </CardDescription>
                  </CardHeader>
                  <CardContent className="space-y-4">
                    {ROLE_CONFIG.map((role) => {
                      const count = stats.roleDistribution[role.name] ?? 0;
                      const pct =
                        totalRolesCount > 0 ? Math.round((count / totalRolesCount) * 100) : 0;

                      return (
                        <div key={role.name} className="space-y-1.5">
                          <div className="flex items-center justify-between text-xs">
                            <span className="font-semibold text-white">{role.name}</span>
                            <span className="font-mono tabular-nums text-[#9ca3af]">
                              {count} ({pct}%)
                            </span>
                          </div>
                          <div className="h-2.5 overflow-hidden rounded-full bg-[#14151c]">
                            <div
                              className={cn("h-full rounded-full transition-all", role.barColor)}
                              style={{ width: `${pct}%` }}
                            />
                          </div>
                        </div>
                      );
                    })}
                  </CardContent>
                </Card>

                {/* Complete 8-Entity Archived Records */}
                <Card>
                  <CardHeader>
                    <div className="flex items-center justify-between">
                      <CardTitle>Archived Records</CardTitle>
                      <Archive
                        className={cn("size-4", totalArchived > 0 ? "text-amber-400" : "text-white/45")}
                        aria-hidden="true"
                      />
                    </div>
                    <CardDescription>
                      {totalArchived} archived record(s) across all 8 entity types.
                    </CardDescription>
                  </CardHeader>
                  <CardContent className="space-y-2">
                    <div className="grid grid-cols-2 gap-2">
                      {archiveBreakdown.map((item) => (
                        <Link
                          key={item.type}
                          to={`/admin/restore?type=${item.type}`}
                          className="flex items-center justify-between rounded-xl border border-white/8 bg-[#14151c]/80 px-3 py-2 text-xs transition-colors hover:border-[#d3fb52]/35 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
                        >
                          <span className="text-white/80">{item.label}</span>
                          <Badge variant={item.count > 0 ? "warning" : "default"} size="sm">
                            {item.count}
                          </Badge>
                        </Link>
                      ))}
                    </div>

                    <Link
                      to="/admin/restore"
                      className="mt-2 inline-flex h-10 w-full items-center justify-center gap-2 rounded-xl bg-[#d3fb52] text-sm font-semibold text-[#14151c] transition-colors hover:bg-[#deff6e] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]"
                    >
                      <Archive className="size-4" aria-hidden="true" />
                      Open Archive
                    </Link>
                  </CardContent>
                </Card>
              </div>
            </section>
          </>
        )
      )}
    </AdminConsoleLayout>
  );
}
