/**
 * @date 2026-11-22
 * @purpose Universal 8-entity Soft-Delete Recycle Bin allowing PlatformAdmins to filter and restore deleted records cleanly.
 */
import { useQueryClient } from "@tanstack/react-query";
import { AlertTriangle, RotateCcw, Trash2 } from "lucide-react";
import { useMemo, useState } from "react";
import { useSearchParams } from "react-router-dom";
import { toast } from "sonner";
import {
  RESTORABLE_ENTITY_TYPES,
  type AdminDashboardStats,
  type RestorableEntityType,
  type SoftDeletedItem,
} from "@/api";
import {
  Badge,
  Button,
  DataTable,
  EmptyState,
  ErrorBanner,
  Pagination,
  SearchInput,
  type DataTableColumn,
} from "@/components/ui";
import { cn } from "@/lib/cn";
import { formatDateTime } from "@/lib/formatters";
import { queryKeys } from "@/lib/queryKeys";
import { AdminConsoleLayout } from "../components/AdminConsoleLayout";
import { useRestoreEntityMutation, useSoftDeletedQuery } from "../hooks/useAdminHooks";

type FilterType = "all" | RestorableEntityType;

export function AdminRestorePage() {
  const queryClient = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();
  const rawType = (searchParams.get("type") ?? "all").toLowerCase();
  const validTypes = Object.values(RESTORABLE_ENTITY_TYPES) as string[];
  const [selectedType, setSelectedType] = useState<FilterType>(
    validTypes.includes(rawType) ? (rawType as RestorableEntityType) : "all",
  );
  const [search, setSearch] = useState("");
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(10);
  const [restoringKey, setRestoringKey] = useState<string | null>(null);
  const [restoreError, setRestoreError] = useState<unknown>(null);

  const cachedStats = queryClient.getQueryData<AdminDashboardStats>(queryKeys.admin.dashboard);
  const softDeletedQuery = useSoftDeletedQuery(selectedType);
  const restoreMutation = useRestoreEntityMutation();

  const rawItems = softDeletedQuery.data ?? [];
  const allItems = useMemo(() => {
    const q = search.trim().toLowerCase();
    if (!q) return rawItems;
    return rawItems.filter(
      (item) =>
        item.displayName.toLowerCase().includes(q) ||
        item.entityType.toLowerCase().includes(q) ||
        String(item.id).includes(q),
    );
  }, [rawItems, search]);

  const countForType = (type: RestorableEntityType): number | undefined => {
    if (!cachedStats) return undefined;
    switch (type) {
      case "student": return cachedStats.softDeletedStudentsCount;
      case "university": return cachedStats.softDeletedUniversitiesCount;
      case "faculty": return cachedStats.softDeletedFacultiesCount;
      case "skill": return cachedStats.softDeletedSkillsCount;
      case "project": return cachedStats.softDeletedProjectsCount;
      case "organization": return cachedStats.softDeletedOrganizationsCount;
      case "event": return cachedStats.softDeletedEventsCount;
      case "badge": return cachedStats.softDeletedBadgesCount;
    }
  };

  const selectType = (nextType: FilterType) => {
    setSelectedType(nextType);
    setPage(1);
    const next = new URLSearchParams(searchParams);
    if (nextType === "all") next.delete("type");
    else next.set("type", nextType);
    setSearchParams(next, { replace: true });
  };

  const totalCount = allItems.length;
  const isPotentiallyTruncated = selectedType !== "all" && rawItems.length >= 200;
  const totalPages = Math.max(1, Math.ceil(totalCount / pageSize));
  const safePage = Math.min(page, totalPages);
  const pagedItems = allItems.slice((safePage - 1) * pageSize, safePage * pageSize);

  const handleRestore = async (item: SoftDeletedItem) => {
    const key = `${item.entityType}-${item.id}`;
    setRestoringKey(key);
    setRestoreError(null);

    try {
      const message = await restoreMutation.mutateAsync({
        entityType: item.entityType,
        id: item.id,
      });
      toast.success(message);
    } catch (error: unknown) {
      setRestoreError(error);
    } finally {
      setRestoringKey(null);
    }
  };

  const columns: DataTableColumn<SoftDeletedItem>[] = [
    {
      key: "entityType",
      header: "Entity Type",
      cell: (row) => <Badge variant="warning">{row.entityType}</Badge>,
    },
    {
      key: "id",
      header: "ID",
      cell: (row) => <span className="font-mono text-xs tabular-nums">#{row.id}</span>,
    },
    {
      key: "displayName",
      header: "Record",
      cell: (row) => <span className="font-medium text-white">{row.displayName}</span>,
    },
    {
      key: "deletedAt",
      header: "Archived On",
      cell: (row) => (
        <span className="font-mono text-xs text-[#9ca3af] tabular-nums whitespace-nowrap">
          {formatDateTime(row.deletedAt)}
        </span>
      ),
    },
    {
      key: "actions",
      header: "Action",
      cell: (row) => {
        const key = `${row.entityType}-${row.id}`;
        const isCurrent = restoringKey === key;
        return (
          <Button
            size="sm"
            variant="primary"
            isLoading={isCurrent}
            disabled={restoringKey !== null && !isCurrent}
            leftIcon={<RotateCcw className="size-3.5" aria-hidden="true" />}
            onClick={() => {
              void handleRestore(row);
            }}
          >
            Restore
          </Button>
        );
      },
    },
  ];

  return (
    <AdminConsoleLayout
      title="Archived Records"
      description="Review and restore archived universities, faculties, students, projects, and campus activities."
    >
      <div className="flex flex-col gap-3 lg:flex-row lg:items-center lg:justify-between">
        <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Entity type filters">
          <button
            type="button"
            aria-pressed={selectedType === "all"}
            onClick={() => selectType("all")}
            className={cn(
              "cursor-pointer rounded-full px-3 py-1.5 text-xs font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]",
              selectedType === "all"
                ? "bg-[#d3fb52] text-[#14151c]"
                : "border border-white/12 bg-[#1b1d26] text-white/75 hover:text-white",
            )}
          >
            All Entities
          </button>

          {Object.values(RESTORABLE_ENTITY_TYPES).map((type) => {
            const c = countForType(type);
            return (
              <button
                key={type}
                type="button"
                aria-pressed={selectedType === type}
                onClick={() => selectType(type)}
                className={cn(
                  "inline-flex cursor-pointer items-center gap-1.5 rounded-full px-3 py-1.5 text-xs font-semibold capitalize transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]",
                  selectedType === type
                    ? "bg-[#d3fb52] text-[#14151c]"
                    : "border border-white/12 bg-[#1b1d26] text-white/75 hover:text-white",
                )}
              >
                <span>{type}</span>
                {c !== undefined && c > 0 && (
                  <span
                    className={cn(
                      "rounded-full px-1.5 py-0.5 font-mono text-[10px] tabular-nums",
                      selectedType === type
                        ? "bg-[#14151c]/15 text-[#14151c]"
                        : "bg-amber-400/20 text-amber-200",
                    )}
                  >
                    {c}
                  </span>
                )}
              </button>
            );
          })}
        </div>

        <SearchInput
          value={search}
          onChange={(val) => {
            setSearch(val);
            setPage(1);
          }}
          placeholder="Search archived name or ID…"
          containerClassName="w-full lg:w-64"
        />
      </div>

      {isPotentiallyTruncated && (
        <div
          role="status"
          className="flex items-center gap-2 rounded-xl border border-amber-400/30 bg-amber-500/10 px-4 py-2.5 text-xs text-amber-200"
        >
          <AlertTriangle className="size-4 shrink-0 text-amber-300" aria-hidden="true" />
          <span>
            Showing the 200 most recent archived records for this entity type. Restore newer items or contact support for older records.
          </span>
        </div>
      )}

      {softDeletedQuery.isError && (
        <ErrorBanner
          error={softDeletedQuery.error}
          onRetry={() => {
            void softDeletedQuery.refetch();
          }}
        />
      )}

      {restoreError !== null && <ErrorBanner error={restoreError} />}

      <DataTable
        columns={columns}
        data={pagedItems}
        keyExtractor={(row) => `${row.entityType}-${row.id}`}
        isLoading={softDeletedQuery.isPending}
        emptyState={
          <EmptyState
            icon={<Trash2 className="size-6" aria-hidden="true" />}
            title="No archived records"
            description="No archived items match the selected filter."
          />
        }
      />

      {totalCount > 0 && (
        <Pagination
          page={safePage}
          totalPages={totalPages}
          totalCount={totalCount}
          pageSize={pageSize}
          pageSizeOptions={[10, 20]}
          onPageChange={setPage}
          onPageSizeChange={(nextSize) => {
            setPageSize(nextSize);
            setPage(1);
          }}
        />
      )}
    </AdminConsoleLayout>
  );
}
