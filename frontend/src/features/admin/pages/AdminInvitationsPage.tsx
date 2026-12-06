/**
 * @date 2026-12-06
 * @purpose PlatformAdmin Project Invitations Moderation console (/admin/invitations) with status filtering, search, expiry visibility, and audited force-cancel.
 */
import { Briefcase, Clock, MailOpen, XCircle } from "lucide-react";
import { useState } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { toast } from "sonner";
import {
  INVITATION_STATUSES,
  type InvitationStatus,
  type ProjectInvitationDto,
} from "@/api";
import {
  Avatar,
  Button,
  CursorPagination,
  DataTable,
  EmptyState,
  ErrorBanner,
  Input,
  Modal,
  SearchInput,
  StatusPill,
  type DataTableColumn,
} from "@/components/ui";
import { useCursorState } from "@/hooks/useCursorState";
import { useDebouncedValue } from "@/hooks/useDebouncedValue";
import { formatDateTime, formatRelativeExpiry } from "@/lib/formatters";
import { AdminConsoleLayout } from "../components/AdminConsoleLayout";
import {
  useAdminCancelInvitationMutation,
  useAdminInvitationsQuery,
} from "../hooks/useAdminHooks";

const STATUS_TABS: readonly { value: InvitationStatus | ""; label: string }[] = [
  { value: "", label: "All Invitations" },
  { value: INVITATION_STATUSES.Pending, label: "Pending" },
  { value: INVITATION_STATUSES.Accepted, label: "Accepted" },
  { value: INVITATION_STATUSES.Rejected, label: "Rejected" },
  { value: INVITATION_STATUSES.Cancelled, label: "Cancelled" },
];

export function AdminInvitationsPage() {
  const [searchParams, setSearchParams] = useSearchParams();
  const initialStatus = (searchParams.get("status") as InvitationStatus | null) ?? "";
  const [statusFilter, setStatusFilter] = useState<InvitationStatus | "">(initialStatus);
  const [search, setSearch] = useState(searchParams.get("search") ?? "");
  const debouncedSearch = useDebouncedValue(search, 300);
  const cursorState = useCursorState(1);
  const setPage = (next: number) => {
    if (next <= 1) cursorState.reset();
  };
  const [pageSize, setPageSize] = useState(20);
  const [cancelTarget, setCancelTarget] = useState<ProjectInvitationDto | null>(null);
  const [cancelReason, setCancelReason] = useState("");
  const [cancelError, setCancelError] = useState<unknown>(null);

  const syncUrl = (nextStatus: InvitationStatus | "", nextSearch: string) => {
    const next = new URLSearchParams();
    if (nextStatus) next.set("status", nextStatus);
    if (nextSearch.trim()) next.set("search", nextSearch.trim());
    setSearchParams(next, { replace: true });
  };

  const invitationsQuery = useAdminInvitationsQuery({
    status: statusFilter || undefined,
    search: debouncedSearch.trim() || undefined,
    ...cursorState.queryArgs,
    pageSize,
  });

  const cancelMutation = useAdminCancelInvitationMutation();

  const handleConfirmCancel = async () => {
    if (!cancelTarget) return;
    setCancelError(null);
    try {
      await cancelMutation.mutateAsync({
        invitationId: cancelTarget.invitationId,
        reason: cancelReason.trim() || undefined,
      });
      toast.success(
        `Cancelled invitation #${cancelTarget.invitationId} for ${cancelTarget.studentName}. Action logged.`,
      );
      setCancelTarget(null);
      setCancelReason("");
    } catch (err: unknown) {
      setCancelError(err);
    }
  };

  const columns: DataTableColumn<ProjectInvitationDto>[] = [
    {
      key: "project",
      header: "Project",
      cell: (row) => (
        <div className="min-w-0 max-w-[220px]">
          <Link
            to={`/projects/${row.projectId}`}
            className="block truncate text-sm font-semibold text-white hover:text-[#d3fb52]"
          >
            {row.projectTitle}
          </Link>
          <p className="text-[11px] text-[#9ca3af] tabular-nums">
            {row.currentMemberCount}/{row.maxTeamSize} seats · {row.projectStatus}
          </p>
        </div>
      ),
    },
    {
      key: "invitee",
      header: "Invitee",
      cell: (row) => (
        <Link
          to={`/students/${row.studentId}`}
          className="flex min-w-0 items-center gap-2 hover:text-[#d3fb52]"
        >
          <Avatar src={row.studentPhotoUrl ?? undefined} name={row.studentName} size="xs" />
          <div className="min-w-0">
            <p className="truncate text-xs font-semibold text-white">{row.studentName}</p>
            <p className="truncate text-[11px] text-[#9ca3af]">
              by {row.senderName}
            </p>
          </div>
        </Link>
      ),
    },
    {
      key: "role",
      header: "Role",
      cellClassName: "whitespace-nowrap",
      cell: (row) => (
        <span className="inline-flex items-center gap-1 rounded-full border border-white/10 bg-[#14151c] px-2.5 py-0.5 text-[11px] text-white/85">
          <Briefcase className="size-3 text-[#d3fb52]" aria-hidden="true" />
          {row.proposedRole || "Member"}
        </span>
      ),
    },
    {
      key: "status",
      header: "Status",
      cellClassName: "whitespace-nowrap",
      cell: (row) => {
        const isPending = row.status === INVITATION_STATUSES.Pending;
        const expiry = isPending ? formatRelativeExpiry(row.expiresAt, row.isExpired) : null;
        return (
          <div className="space-y-1">
            <StatusPill status={isPending && row.isExpired ? "Expired" : row.status} />
            {expiry && (
              <p className="flex items-center gap-1 text-[10px] text-amber-200/80">
                <Clock className="size-2.5" aria-hidden="true" />
                {expiry}
              </p>
            )}
          </div>
        );
      },
    },
    {
      key: "createdAt",
      header: "Sent",
      cellClassName: "whitespace-nowrap",
      cell: (row) => (
        <span className="font-mono text-xs text-[#9ca3af] tabular-nums">
          {formatDateTime(row.createdAt)}
        </span>
      ),
    },
    {
      key: "actions",
      header: "Moderation",
      cellClassName: "whitespace-nowrap text-right",
      headerClassName: "text-right",
      cell: (row) =>
        row.status === INVITATION_STATUSES.Pending ? (
          <Button
            size="sm"
            variant="danger"
            leftIcon={<XCircle className="size-3.5" aria-hidden="true" />}
            onClick={() => {
              setCancelError(null);
              setCancelReason("");
              setCancelTarget(row);
            }}
          >
            Force Cancel
          </Button>
        ) : (
          <span className="text-xs text-white/40">—</span>
        ),
    },
  ];

  return (
    <AdminConsoleLayout
      title="Project Invitations Moderation"
      description="Inspect all campus squad proposals across projects and release stuck reserved seats with full audit trail logging."
    >
      <div className="flex flex-col gap-3 rounded-2xl border border-white/[0.085] bg-[#1b1d26] p-4 lg:flex-row lg:items-center lg:justify-between">
        <div
          className="no-scrollbar flex items-center gap-1.5 overflow-x-auto"
          role="group"
          aria-label="Filter invitations by status"
        >
          {STATUS_TABS.map((tab) => {
            const active = statusFilter === tab.value;
            return (
              <button
                key={tab.value || "all"}
                type="button"
                aria-pressed={active}
                onClick={() => {
                  setStatusFilter(tab.value);
                  setPage(1);
                  syncUrl(tab.value, search);
                }}
                className={
                  active
                    ? "shrink-0 cursor-pointer rounded-xl bg-[#d3fb52] px-3.5 py-1.5 text-xs font-bold text-[#14151c]"
                    : "shrink-0 cursor-pointer rounded-xl border border-white/10 bg-[#14151c] px-3.5 py-1.5 text-xs font-semibold text-white/75 hover:border-[#d3fb52]/35 hover:text-white"
                }
              >
                {tab.label}
              </button>
            );
          })}
        </div>

        <SearchInput
          value={search}
          onChange={(val) => {
            setSearch(val);
            setPage(1);
            syncUrl(statusFilter, val);
          }}
          placeholder="Search project, student, sender, role…"
          containerClassName="w-full lg:w-80"
        />
      </div>

      {invitationsQuery.isError && (
        <ErrorBanner
          error={invitationsQuery.error}
          onRetry={() => void invitationsQuery.refetch()}
        />
      )}

      <DataTable
        columns={columns}
        data={invitationsQuery.data?.items ?? []}
        keyExtractor={(row) => row.invitationId}
        isLoading={invitationsQuery.isPending}
        isFetching={invitationsQuery.isFetching}
        stickyFirstColumn
        emptyState={
          <EmptyState
            icon={<MailOpen className="size-6" aria-hidden="true" />}
            title="No project invitations found"
            description="Adjust the status filter or search term to inspect squad invitations."
          />
        }
      />

      {invitationsQuery.data && invitationsQuery.data.totalCount > 0 && (
        <CursorPagination
          page={cursorState.page}
          pageSize={invitationsQuery.data.pageSize}
          itemCount={invitationsQuery.data.items.length}
          totalCount={invitationsQuery.data.totalCount}
          hasNextPage={Boolean(invitationsQuery.data.hasNextPage)}
          hasPreviousPage={Boolean(invitationsQuery.data.hasPreviousPage) || cursorState.page > 1}
          nextCursor={invitationsQuery.data.nextCursor}
          previousCursor={invitationsQuery.data.previousCursor}
          isFetching={invitationsQuery.isFetching}
          pageSizeOptions={[10, 20, 50]}
          onNext={cursorState.goNext}
          onPrevious={cursorState.goPrevious}
          onFirst={cursorState.reset}
          onPageSizeChange={(nextSize) => {
            setPageSize(nextSize);
            cursorState.reset();
          }}
        />
      )}

      <Modal
        open={Boolean(cancelTarget)}
        onClose={() => setCancelTarget(null)}
        title={`Force-Cancel Invitation #${cancelTarget?.invitationId ?? ""}`}
        description={
          cancelTarget
            ? `Releases ${cancelTarget.studentName}'s reserved seat on "${cancelTarget.projectTitle}" and notifies the student. This action is written to the immutable Audit Log.`
            : undefined
        }
        size="sm"
        preventClose={cancelMutation.isPending}
        footer={
          <>
            <Button
              variant="ghost"
              onClick={() => setCancelTarget(null)}
              disabled={cancelMutation.isPending}
            >
              Keep Pending
            </Button>
            <Button
              variant="danger"
              isLoading={cancelMutation.isPending}
              onClick={() => void handleConfirmCancel()}
            >
              Confirm Force Cancel
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          {cancelError !== null && <ErrorBanner error={cancelError} />}
          <Input
            label="Moderation reason (optional, recorded in audit log)"
            placeholder="e.g. Stale seat lock / spam report"
            maxLength={300}
            value={cancelReason}
            onChange={(e) => setCancelReason(e.target.value)}
          />
        </div>
      </Modal>
    </AdminConsoleLayout>
  );
}
