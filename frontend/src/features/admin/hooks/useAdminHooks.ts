/**
 * @date 2026-12-06
 * @purpose TanStack Query hooks for PlatformAdmin governance with narrow, surgical query invalidations.
 */
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  adminApi,
  universitiesApi,
  type AdminInvitationQueryParams,
  type AdminLeaderboardDigestPayload,
  type AdminProjectMatchDigestPayload,
  type AdminStudentSearchParams,
  type AuditLogQueryParams,
  type CreateFacultyPayload,
  type CreateUniversityPayload,
  type OrganizationRequestQueryParams,
  type RestorableEntityType,
  type ReviewOrganizationProposalPayload,
  type SendAdminReportPayload,
  type UniversityListParams,
  type UpdateFacultyPayload,
  type UpdateUniversityPayload,
  type UserRole,
} from "@/api";
import { QUERY_CACHE } from "@/lib/queryClient";
import { queryKeys } from "@/lib/queryKeys";

const AUDIT_LOGS_PREFIX = ["admin", "audit-logs"] as const;
const SOFT_DELETED_PREFIX = ["admin", "soft-deleted"] as const;
const ORG_REQUESTS_PREFIX = ["admin", "organization-requests"] as const;
const ADMIN_INVITATIONS_PREFIX = ["admin", "invitations"] as const;

export function useAdminDashboardQuery() {
  return useQuery({
    queryKey: queryKeys.admin.dashboard,
    queryFn: ({ signal }) => adminApi.getDashboard(signal),
    ...QUERY_CACHE.DASHBOARD,
  });
}

export function useUniversitiesListQuery(params: UniversityListParams) {
  return useQuery({
    queryKey: queryKeys.universities.list(params as Record<string, unknown>),
    queryFn: ({ signal }) => universitiesApi.list(params, signal),
    placeholderData: keepPreviousData,
  });
}

export function useUniversityFacultiesQuery(universityId: number | null) {
  return useQuery({
    queryKey: queryKeys.universities.faculties(universityId ?? 0),
    queryFn: ({ signal }) => universitiesApi.getFaculties(universityId!, signal),
    enabled: universityId !== null && universityId > 0,
  });
}

export function useCreateUniversityMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (payload: CreateUniversityPayload) => universitiesApi.create(payload),
    onSuccess: () => {
      void Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.universities.all }),
        queryClient.invalidateQueries({ queryKey: queryKeys.admin.dashboard }),
        queryClient.invalidateQueries({ queryKey: AUDIT_LOGS_PREFIX }),
      ]);
    },
  });
}

export function useUpdateUniversityMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ id, payload }: { id: number; payload: UpdateUniversityPayload }) =>
      universitiesApi.update(id, payload),
    onSuccess: () => {
      void Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.universities.all }),
        queryClient.invalidateQueries({ queryKey: AUDIT_LOGS_PREFIX }),
      ]);
    },
  });
}

export function useDeleteUniversityMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (id: number) => universitiesApi.remove(id),
    onSuccess: () => {
      void Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.universities.all }),
        queryClient.invalidateQueries({ queryKey: queryKeys.admin.dashboard }),
        queryClient.invalidateQueries({ queryKey: SOFT_DELETED_PREFIX }),
        queryClient.invalidateQueries({ queryKey: AUDIT_LOGS_PREFIX }),
      ]);
    },
  });
}

export function useCreateFacultyMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({
      universityId,
      payload,
    }: {
      universityId: number;
      payload: CreateFacultyPayload;
    }) => universitiesApi.createFaculty(universityId, payload),
    onSuccess: (_data, variables) => {
      void Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.universities.all }),
        queryClient.invalidateQueries({
          queryKey: queryKeys.universities.faculties(variables.universityId),
        }),
        queryClient.invalidateQueries({ queryKey: queryKeys.admin.dashboard }),
      ]);
    },
  });
}

export function useUpdateFacultyMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({
      facultyId,
      payload,
    }: {
      facultyId: number;
      universityId: number;
      payload: UpdateFacultyPayload;
    }) => universitiesApi.updateFaculty(facultyId, payload),
    onSuccess: (_data, variables) => {
      void Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.universities.all }),
        queryClient.invalidateQueries({
          queryKey: queryKeys.universities.faculties(variables.universityId),
        }),
      ]);
    },
  });
}

export function useDeleteFacultyMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ facultyId }: { facultyId: number; universityId: number }) =>
      universitiesApi.removeFaculty(facultyId),
    onSuccess: (_data, variables) => {
      void Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.universities.all }),
        queryClient.invalidateQueries({
          queryKey: queryKeys.universities.faculties(variables.universityId),
        }),
        queryClient.invalidateQueries({ queryKey: queryKeys.admin.dashboard }),
        queryClient.invalidateQueries({ queryKey: SOFT_DELETED_PREFIX }),
      ]);
    },
  });
}

export function useAdminStudentSearchQuery(params: AdminStudentSearchParams) {
  return useQuery({
    queryKey: queryKeys.students.directory({ scope: "admin", ...params }),
    queryFn: ({ signal }) => adminApi.searchStudents(params, signal),
    placeholderData: keepPreviousData,
  });
}

export function useUpdateStudentRoleMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ studentId, role }: { studentId: number; role: UserRole }) =>
      adminApi.updateStudentRole(studentId, { role }),
    onSuccess: () => {
      void Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.students.all }),
        queryClient.invalidateQueries({ queryKey: queryKeys.admin.dashboard }),
        queryClient.invalidateQueries({ queryKey: AUDIT_LOGS_PREFIX }),
      ]);
    },
  });
}

export function useSoftDeletedQuery(entityType?: RestorableEntityType | "all") {
  const filterParam = entityType && entityType !== "all" ? entityType : undefined;
  return useQuery({
    queryKey: queryKeys.admin.softDeleted(filterParam),
    queryFn: ({ signal }) => adminApi.getSoftDeleted(filterParam, signal),
  });
}

export function useRestoreEntityMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ entityType, id }: { entityType: string; id: number }) =>
      adminApi.restoreEntity(entityType.toLowerCase(), id),
    onSuccess: (_msg, variables) => {
      const normalized = variables.entityType.toLowerCase();
      const tasks: Promise<void>[] = [
        queryClient.invalidateQueries({ queryKey: queryKeys.admin.dashboard }),
        queryClient.invalidateQueries({ queryKey: SOFT_DELETED_PREFIX }),
        queryClient.invalidateQueries({ queryKey: AUDIT_LOGS_PREFIX }),
      ];
      if (normalized === "university" || normalized === "faculty") {
        tasks.push(queryClient.invalidateQueries({ queryKey: queryKeys.universities.all }));
      } else if (normalized === "skill") {
        tasks.push(queryClient.invalidateQueries({ queryKey: queryKeys.skills.all }));
      } else if (normalized === "project") {
        tasks.push(queryClient.invalidateQueries({ queryKey: queryKeys.projects.all }));
      } else if (normalized === "organization") {
        tasks.push(queryClient.invalidateQueries({ queryKey: queryKeys.organizations.all }));
      } else if (normalized === "event") {
        tasks.push(queryClient.invalidateQueries({ queryKey: queryKeys.events.all }));
      } else if (normalized === "badge") {
        tasks.push(queryClient.invalidateQueries({ queryKey: queryKeys.badges.all }));
      } else if (normalized === "student") {
        tasks.push(queryClient.invalidateQueries({ queryKey: queryKeys.students.all }));
      }
      void Promise.all(tasks);
    },
  });
}

export function useAuditLogsQuery(params: AuditLogQueryParams) {
  return useQuery({
    queryKey: queryKeys.admin.auditLogs(params as Record<string, unknown>),
    queryFn: ({ signal }) => adminApi.getAuditLogs(params, signal),
    placeholderData: keepPreviousData,
  });
}

export function useAuditLogFacetsQuery() {
  return useQuery({
    queryKey: queryKeys.admin.auditLogFacets,
    queryFn: ({ signal }) => adminApi.getAuditLogFacets(signal),
    ...QUERY_CACHE.DASHBOARD,
    retry: false,
  });
}

export function useAdminInvitationsQuery(params: AdminInvitationQueryParams) {
  return useQuery({
    queryKey: queryKeys.admin.invitations(params),
    queryFn: ({ signal }) => adminApi.getInvitations(params, signal),
    placeholderData: keepPreviousData,
    ...QUERY_CACHE.LIVE,
  });
}

export function useAdminCancelInvitationMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ invitationId, reason }: { invitationId: number; reason?: string }) =>
      adminApi.cancelInvitation(invitationId, reason),
    onSuccess: (cancelled) => {
      void Promise.all([
        queryClient.invalidateQueries({ queryKey: ADMIN_INVITATIONS_PREFIX }),
        queryClient.invalidateQueries({ queryKey: queryKeys.admin.dashboard }),
        queryClient.invalidateQueries({ queryKey: AUDIT_LOGS_PREFIX }),
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.workspace(cancelled.projectId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.invitations.all }),
      ]);
    },
  });
}

export function useAdminEmailTemplatesQuery() {
  return useQuery({
    queryKey: queryKeys.admin.templates,
    queryFn: ({ signal }) => adminApi.getEmailTemplates(signal),
    ...QUERY_CACHE.CATALOG,
  });
}

export function useAdminTemplatePreviewQuery(templateName: string | null) {
  return useQuery({
    queryKey: queryKeys.admin.templatePreview(templateName ?? ""),
    queryFn: ({ signal }) => adminApi.getEmailTemplatePreview(templateName!, signal),
    enabled: Boolean(templateName),
    ...QUERY_CACHE.CATALOG,
  });
}

export function useSendPlatformReportMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (payload?: SendAdminReportPayload) => adminApi.sendPlatformSummaryReport(payload),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: AUDIT_LOGS_PREFIX });
    },
  });
}

export function useDispatchLeaderboardDigestMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (payload: AdminLeaderboardDigestPayload) =>
      adminApi.dispatchLeaderboardDigest(payload),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: AUDIT_LOGS_PREFIX });
    },
  });
}

export function useDispatchProjectMatchDigestMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (payload: AdminProjectMatchDigestPayload) =>
      adminApi.dispatchProjectMatchDigest(payload),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: AUDIT_LOGS_PREFIX });
    },
  });
}

export function useAdminOrganizationRequestsQuery(params: OrganizationRequestQueryParams) {
  return useQuery({
    queryKey: queryKeys.admin.organizationRequests(params),
    placeholderData: keepPreviousData,
    queryFn: ({ signal }) => adminApi.getOrganizationRequests(params, signal),
  });
}

export function useReviewOrganizationRequestMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({
      requestId,
      payload,
    }: {
      requestId: number;
      payload: ReviewOrganizationProposalPayload;
    }) => adminApi.reviewOrganizationRequest(requestId, payload),
    onSuccess: () => {
      void Promise.all([
        queryClient.invalidateQueries({ queryKey: ORG_REQUESTS_PREFIX }),
        queryClient.invalidateQueries({ queryKey: queryKeys.admin.dashboard }),
        queryClient.invalidateQueries({ queryKey: AUDIT_LOGS_PREFIX }),
        queryClient.invalidateQueries({ queryKey: queryKeys.organizations.all }),
        queryClient.invalidateQueries({ queryKey: queryKeys.students.all }),
      ]);
    },
  });
}
