/**
 * @date 2026-12-06
 * @purpose Immutable AuditLog viewer with dynamic action/entity facets, date range, entity ID, keyword search, streaming CSV/JSON export, URL sync, and keyboard-navigable diff modal.
 */
import {
  ChevronLeft,
  ChevronRight,
  ClipboardList,
  Download,
  Eye,
  FileJson,
  FilterX,
} from "lucide-react";
import { useEffect, useMemo, useState } from "react";
import { useSearchParams } from "react-router-dom";
import { toast } from "sonner";
import { adminApi, type AuditLogItem } from "@/api";
import {
  Badge,
  Button,
  CursorPagination,
  DataTable,
  EmptyState,
  ErrorBanner,
  Input,
  Modal,
  SearchInput,
  Select,
  type DataTableColumn,
  type SelectOption,
} from "@/components/ui";
import { useCursorState } from "@/hooks/useCursorState";
import { useDebouncedValue } from "@/hooks/useDebouncedValue";
import { cn } from "@/lib/cn";
import { triggerBlobDownload, triggerFileDownload } from "@/lib/downloadFile";
import { computeJsonDiffEntries, formatDateTime } from "@/lib/formatters";
import { AdminConsoleLayout } from "../components/AdminConsoleLayout";
import { useAuditLogFacetsQuery, useAuditLogsQuery } from "../hooks/useAdminHooks";

const BASE_ENTITY_TYPES = [
  "Student",
  "University",
  "Faculty",
  "Skill",
  "Project",
  "ProjectInvitation",
  "Organization",
  "OrganizationCreationRequest",
  "OrganizationMember",
  "OrganizationUnit",
  "Event",
  "SessionAttendance",
  "Badge",
  "ScoreTransaction",
  "Communication",
] as const;

function formatJsonValue(raw: string | null): string {
  if (!raw) {
    return "null";
  }
  try {
    return JSON.stringify(JSON.parse(raw), null, 2);
  } catch {
    return raw;
  }
}

export function AdminAuditLogsPage() {
  const [searchParams, setSearchParams] = useSearchParams();
  const [actionFilter, setActionFilter] = useState(searchParams.get("action") ?? "");
  const [entityTypeFilter, setEntityTypeFilter] = useState(searchParams.get("entityType") ?? "");
  const [actorIdInput, setActorIdInput] = useState(searchParams.get("actorStudentId") ?? "");
  const [entityIdInput, setEntityIdInput] = useState(searchParams.get("entityId") ?? "");
  const [fromDate, setFromDate] = useState(searchParams.get("from") ?? "");
  const [toDate, setToDate] = useState(searchParams.get("to") ?? "");
  const [searchInput, setSearchInput] = useState(searchParams.get("search") ?? "");
  const debouncedSearch = useDebouncedValue(searchInput, 300);
  const debouncedAction = useDebouncedValue(actionFilter, 250);
  const cursorState = useCursorState(1);
  const page = cursorState.page;
  const setPage = (next: number) => {
    if (next <= 1) cursorState.reset();
  };
  const [pageSize, setPageSize] = useState(20);
  const [selectedLog, setSelectedLog] = useState<AuditLogItem | null>(null);
  const [isExportingCsv, setIsExportingCsv] = useState(false);

  const facetsQuery = useAuditLogFacetsQuery();

  const entityTypeOptions = useMemo<SelectOption[]>(() => {
    const merged = Array.from(
      new Set([...BASE_ENTITY_TYPES, ...(facetsQuery.data?.entityTypes ?? [])]),
    ).sort((a, b) => a.localeCompare(b));
    return [
      { value: "", label: "All Entity Types" },
      ...merged.map((t) => ({ value: t, label: t })),
    ];
  }, [facetsQuery.data?.entityTypes]);

  const actionSuggestions = facetsQuery.data?.actions ?? [];

  const parsedActorId = Number.parseInt(actorIdInput.trim(), 10);
  const filterParams = useMemo(
    () => ({
      action: debouncedAction.trim() || undefined,
      entityType: entityTypeFilter || undefined,
      actorStudentId:
        Number.isInteger(parsedActorId) && parsedActorId > 0 ? parsedActorId : undefined,
      entityId: entityIdInput.trim() || undefined,
      from: fromDate ? new Date(`${fromDate}T00:00:00Z`).toISOString() : undefined,
      to: toDate ? new Date(`${toDate}T23:59:59Z`).toISOString() : undefined,
      search: debouncedSearch.trim() || undefined,
    }),
    [debouncedAction, entityTypeFilter, parsedActorId, entityIdInput, fromDate, toDate, debouncedSearch],
  );

  const activeFilterCount = [
    actionFilter.trim(),
    entityTypeFilter,
    actorIdInput.trim(),
    entityIdInput.trim(),
    fromDate,
    toDate,
    searchInput.trim(),
  ].filter(Boolean).length;

  useEffect(() => {
    const next = new URLSearchParams();
    if (actionFilter.trim()) next.set("action", actionFilter.trim());
    if (entityTypeFilter) next.set("entityType", entityTypeFilter);
    if (actorIdInput.trim()) next.set("actorStudentId", actorIdInput.trim());
    if (entityIdInput.trim()) next.set("entityId", entityIdInput.trim());
    if (fromDate) next.set("from", fromDate);
    if (toDate) next.set("to", toDate);
    if (searchInput.trim()) next.set("search", searchInput.trim());
    if (page > 1) next.set("page", String(page));
    setSearchParams(next, { replace: true });
  }, [
    actionFilter,
    entityTypeFilter,
    actorIdInput,
    entityIdInput,
    fromDate,
    toDate,
    searchInput,
    page,
    setSearchParams,
  ]);

  const auditLogsQuery = useAuditLogsQuery({
    ...filterParams,
    ...cursorState.queryArgs,
    pageSize,
  });

  const rows = auditLogsQuery.data?.items ?? [];
  const selectedIdx = selectedLog
    ? rows.findIndex((r) => r.auditLogId === selectedLog.auditLogId)
    : -1;

  // Keyboard ArrowLeft / ArrowRight navigation inside diff modal.
  useEffect(() => {
    if (!selectedLog || selectedIdx < 0) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "ArrowLeft" && selectedIdx > 0) {
        e.preventDefault();
        setSelectedLog(rows[selectedIdx - 1] ?? null);
      } else if (e.key === "ArrowRight" && selectedIdx < rows.length - 1) {
        e.preventDefault();
        setSelectedLog(rows[selectedIdx + 1] ?? null);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [selectedLog, selectedIdx, rows]);

  const clearFilters = () => {
    setActionFilter("");
    setEntityTypeFilter("");
    setActorIdInput("");
    setEntityIdInput("");
    setFromDate("");
    setToDate("");
    setSearchInput("");
    setPage(1);
  };

  const handleExportCsv = async () => {
    setIsExportingCsv(true);
    try {
      const { blob, fileName } = await adminApi.exportAuditLogsCsv(filterParams);
      triggerBlobDownload(blob, fileName);
      toast.success(`Exported ${fileName}`);
    } catch (err: unknown) {
      toast.error(err instanceof Error ? err.message : "Could not export audit logs CSV.");
    } finally {
      setIsExportingCsv(false);
    }
  };

  const handleExportJson = () => {
    const stamp = new Date().toISOString().slice(0, 16).replace(/[:T]/g, "-");
    triggerFileDownload(
      JSON.stringify(rows, null, 2),
      `teamup-audit-logs-page-${page}-${stamp}.json`,
      "application/json;charset=utf-8",
    );
    toast.success(`Exported ${rows.length} audit entry(ies) as JSON.`);
  };

  const columns: DataTableColumn<AuditLogItem>[] = [
    {
      key: "occurredAt",
      header: "Timestamp",
      headerClassName: "px-3",
      cellClassName: "px-3 whitespace-nowrap",
      cell: (row) => (
        <span className="font-mono text-xs text-[#9ca3af] tabular-nums">
          {formatDateTime(row.occurredAt)}
        </span>
      ),
    },
    {
      key: "action",
      header: "Action",
      headerClassName: "px-3",
      cellClassName: "px-3",
      cell: (row) => <Badge variant="accent" size="sm">{row.action}</Badge>,
    },
    {
      key: "target",
      header: "Entity",
      headerClassName: "px-3",
      cellClassName: "px-3",
      cell: (row) => (
        <span
          title={`${row.entityType} #${row.entityId}`}
          className="block max-w-[165px] truncate text-xs font-medium text-white"
        >
          {row.entityType} <span className="font-mono text-[#9ca3af]">#{row.entityId}</span>
        </span>
      ),
    },
    {
      key: "actor",
      header: "Administrator",
      headerClassName: "px-3",
      cellClassName: "px-3",
      cell: (row) => (
        <div className="text-xs">
          <p title={row.actorEmail ?? "System"} className="max-w-[155px] truncate text-white/90">
            {row.actorEmail ?? "System"}
          </p>
        </div>
      ),
    },
    {
      key: "clientIp",
      header: "Client IP",
      headerClassName: "px-3",
      cellClassName: "px-3 whitespace-nowrap",
      cell: (row) => (
        <span className="font-mono text-xs text-[#9ca3af]">{row.clientIp ?? "—"}</span>
      ),
    },
    {
      key: "diff",
      header: "Details",
      headerClassName: "px-3 text-right",
      cellClassName: "px-3 text-right whitespace-nowrap",
      cell: (row) => (
        <Button
          size="sm"
          variant="secondary"
          leftIcon={<Eye className="size-3.5" aria-hidden="true" />}
          onClick={() => setSelectedLog(row)}
        >
          Inspect Diff
        </Button>
      ),
    },
  ];

  const structuredEntries = selectedLog
    ? computeJsonDiffEntries(selectedLog.oldValues, selectedLog.newValues)
    : [];

  return (
    <AdminConsoleLayout
      title="Activity Log"
      description="Inspect immutable audit records across universities, faculties, roles, invitations, and restores."
      actions={
        <>
          <Button
            variant="outline"
            size="sm"
            isLoading={isExportingCsv}
            leftIcon={<Download className="size-3.5" aria-hidden="true" />}
            onClick={() => void handleExportCsv()}
          >
            Export CSV
          </Button>
          <Button
            variant="outline"
            size="sm"
            disabled={rows.length === 0}
            leftIcon={<FileJson className="size-3.5" aria-hidden="true" />}
            onClick={handleExportJson}
          >
            JSON
          </Button>
          <Button
            variant="secondary"
            size="sm"
            leftIcon={<FilterX className="size-3.5" aria-hidden="true" />}
            onClick={clearFilters}
          >
            Reset Filters{activeFilterCount > 0 ? ` (${activeFilterCount})` : ""}
          </Button>
        </>
      }
    >
      <div className="space-y-3 rounded-2xl border border-white/[0.085] bg-[#1b1d26] p-4">
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <div className="sm:col-span-2 lg:col-span-1">
            <label className="mb-1.5 block text-[13px] font-medium text-white/85">Search</label>
            <SearchInput
              value={searchInput}
              onChange={(val) => {
                setSearchInput(val);
                setPage(1);
              }}
              placeholder="Actor email, payload, ID…"
            />
          </div>

          <div>
            <Input
              label="Action"
              list="audit-action-facets"
              placeholder="e.g. RoleChanged, EntityRestored"
              value={actionFilter}
              onChange={(e) => {
                setActionFilter(e.target.value);
                setPage(1);
              }}
            />
            <datalist id="audit-action-facets">
              {actionSuggestions.map((act) => (
                <option key={act} value={act} />
              ))}
            </datalist>
          </div>

          <Select
            label="Entity Type"
            value={entityTypeFilter}
            options={entityTypeOptions}
            onChange={(e) => {
              setEntityTypeFilter(e.target.value);
              setPage(1);
            }}
          />

          <Input
            label="Administrator ID"
            type="number"
            min={1}
            placeholder="e.g. 1"
            value={actorIdInput}
            onChange={(e) => {
              setActorIdInput(e.target.value);
              setPage(1);
            }}
          />
        </div>

        <div className="grid gap-3 sm:grid-cols-3">
          <Input
            label="Entity ID"
            placeholder="Exact record ID (e.g. 42)"
            value={entityIdInput}
            onChange={(e) => {
              setEntityIdInput(e.target.value);
              setPage(1);
            }}
          />
          <Input
            label="From date (UTC)"
            type="date"
            value={fromDate}
            onChange={(e) => {
              setFromDate(e.target.value);
              setPage(1);
            }}
          />
          <Input
            label="To date (UTC)"
            type="date"
            value={toDate}
            onChange={(e) => {
              setToDate(e.target.value);
              setPage(1);
            }}
          />
        </div>
      </div>

      {auditLogsQuery.isError && (
        <ErrorBanner
          error={auditLogsQuery.error}
          onRetry={() => {
            void auditLogsQuery.refetch();
          }}
        />
      )}

      <DataTable
        columns={columns}
        data={rows}
        keyExtractor={(row) => row.auditLogId}
        isLoading={auditLogsQuery.isPending}
        emptyState={
          <EmptyState
            icon={<ClipboardList className="size-6" aria-hidden="true" />}
            title="No audit log entries match your filters"
            description="Clear filters or perform a role/recovery action to inspect recorded events."
            action={
              <Button variant="secondary" onClick={clearFilters}>
                Clear Filters
              </Button>
            }
          />
        }
      />

      {auditLogsQuery.data && (
        <CursorPagination
          page={cursorState.page}
          pageSize={auditLogsQuery.data.pageSize}
          itemCount={auditLogsQuery.data.items.length}
          totalCount={auditLogsQuery.data.totalCount}
          hasNextPage={Boolean(auditLogsQuery.data.hasNextPage)}
          hasPreviousPage={Boolean(auditLogsQuery.data.hasPreviousPage) || cursorState.page > 1}
          nextCursor={auditLogsQuery.data.nextCursor}
          previousCursor={auditLogsQuery.data.previousCursor}
          isFetching={auditLogsQuery.isFetching}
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
        open={selectedLog !== null}
        onClose={() => setSelectedLog(null)}
        size="lg"
        title={`Audit Entry #${selectedLog?.auditLogId ?? ""} · ${selectedLog?.action ?? ""}`}
        description={
          selectedLog
            ? `${selectedLog.entityType} #${selectedLog.entityId} · ${formatDateTime(selectedLog.occurredAt)} · IP: ${selectedLog.clientIp ?? "N/A"}`
            : undefined
        }
        footer={
          selectedIdx >= 0 ? (
            <div className="flex w-full items-center justify-between gap-2">
              <span className="font-mono text-[11px] text-white/50">
                Entry {selectedIdx + 1} of {rows.length} (←/→ keys)
              </span>
              <div className="flex items-center gap-2">
                <Button
                  size="sm"
                  variant="outline"
                  disabled={selectedIdx <= 0}
                  leftIcon={<ChevronLeft className="size-3.5" aria-hidden="true" />}
                  onClick={() => setSelectedLog(rows[selectedIdx - 1] ?? null)}
                >
                  Previous
                </Button>
                <Button
                  size="sm"
                  variant="outline"
                  disabled={selectedIdx >= rows.length - 1}
                  onClick={() => setSelectedLog(rows[selectedIdx + 1] ?? null)}
                >
                  Next
                  <ChevronRight className="ml-1 size-3.5" aria-hidden="true" />
                </Button>
              </div>
            </div>
          ) : undefined
        }
      >
        {selectedLog && (
          <div className="space-y-5">
            {structuredEntries.length > 0 && (
              <div className="overflow-hidden rounded-xl border border-white/10 bg-[#14151c]">
                <div className="border-b border-white/[0.08] px-3.5 py-2 text-xs font-semibold uppercase tracking-wider text-[#9ca3af]">
                  Field-by-Field Comparison
                </div>
                <div className="overflow-x-auto">
                  <table className="w-full border-collapse text-left text-xs">
                    <thead>
                      <tr className="border-b border-white/[0.08] text-[#9ca3af]">
                        <th className="px-3.5 py-2 font-medium">Property</th>
                        <th className="px-3.5 py-2 font-medium">Before</th>
                        <th className="px-3.5 py-2 font-medium">After</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-white/[0.06]">
                      {structuredEntries.map((entry) => (
                        <tr key={entry.field}>
                          <td className="px-3.5 py-2 font-mono font-semibold text-white">
                            {entry.field}
                          </td>
                          <td
                            className={cn(
                              "break-words px-3.5 py-2 font-mono",
                              entry.changed ? "text-red-300" : "text-[#9ca3af]",
                            )}
                          >
                            {entry.before}
                          </td>
                          <td
                            className={cn(
                              "break-words px-3.5 py-2 font-mono",
                              entry.changed ? "text-emerald-300" : "text-[#9ca3af]",
                            )}
                          >
                            {entry.after}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </div>
            )}

            <div className="grid gap-4 md:grid-cols-2">
              <div className="space-y-1.5">
                <p className="text-xs font-semibold uppercase tracking-wider text-[#9ca3af]">
                  Previous Values
                </p>
                <pre className="max-h-56 overflow-auto rounded-xl border border-white/10 bg-[#14151c] p-3.5 font-mono text-xs text-red-200/90">
                  {formatJsonValue(selectedLog.oldValues)}
                </pre>
              </div>
              <div className="space-y-1.5">
                <p className="text-xs font-semibold uppercase tracking-wider text-[#9ca3af]">
                  Updated Values
                </p>
                <pre className="max-h-56 overflow-auto rounded-xl border border-white/10 bg-[#14151c] p-3.5 font-mono text-xs text-emerald-200/95">
                  {formatJsonValue(selectedLog.newValues)}
                </pre>
              </div>
            </div>
          </div>
        )}
      </Modal>
    </AdminConsoleLayout>
  );
}
