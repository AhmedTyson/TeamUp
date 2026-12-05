/**
 * @date 2026-12-06
 * @purpose TanStack Query hooks and targeted cache invalidation for Project Invitations (student inbox & creator recruitment flows).
 */
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import {
  invitationsApi,
  type BulkSendProjectInvitationPayload,
  type InvitationStatus,
  type SendProjectInvitationPayload,
} from "@/api";
import { QUERY_CACHE } from "@/lib/queryClient";
import { queryKeys } from "@/lib/queryKeys";

export function useMyInvitationsQuery(status?: InvitationStatus | "", enabled = true) {
  return useQuery({
    queryKey: queryKeys.invitations.mine(status || undefined),
    queryFn: ({ signal }) => invitationsApi.getMyInvitations(status || undefined, signal),
    enabled,
    ...QUERY_CACHE.LIVE,
  });
}

export function useMyPendingInvitationCountQuery(enabled = true) {
  return useQuery({
    queryKey: queryKeys.invitations.myPendingCount,
    queryFn: ({ signal }) => invitationsApi.getMyPendingCount(signal),
    enabled,
    refetchInterval: enabled ? 60_000 : false,
    retry: false,
    ...QUERY_CACHE.LIVE,
  });
}

export function useProjectInvitationsQuery(
  projectId: number,
  status?: InvitationStatus | "",
  enabled = true,
) {
  return useQuery({
    queryKey: queryKeys.projects.invitations(projectId, status || undefined),
    queryFn: ({ signal }) =>
      invitationsApi.getProjectInvitations(projectId, status || undefined, signal),
    enabled: enabled && Number.isInteger(projectId) && projectId > 0,
    ...QUERY_CACHE.LIVE,
  });
}

export function useSendInvitationMutation(projectId: number) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (payload: SendProjectInvitationPayload) =>
      invitationsApi.sendInvitation(projectId, payload),
    onSuccess: async (created) => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.workspace(projectId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.invitations(projectId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.recommendations(projectId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.admin.dashboard }),
      ]);
      toast.success(`Invitation sent to ${created.studentName}.`);
    },
  });
}

export function useBulkSendInvitationsMutation(projectId: number) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (payload: BulkSendProjectInvitationPayload) =>
      invitationsApi.sendBulkInvitations(projectId, payload),
    onSuccess: async (created) => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.workspace(projectId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.invitations(projectId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.recommendations(projectId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.admin.dashboard }),
      ]);
      toast.success(
        `${created.length} ${created.length === 1 ? "invitation" : "invitations"} sent.`,
      );
    },
  });
}

export function useCancelInvitationMutation(projectId: number) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (invitationId: number) => invitationsApi.cancelInvitation(projectId, invitationId),
    onSuccess: async (cancelled) => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.workspace(projectId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.invitations(projectId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.recommendations(projectId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.admin.dashboard }),
      ]);
      toast.success(`Invitation to ${cancelled.studentName} cancelled. Seat released.`);
    },
    onError: (err: unknown) => {
      toast.error(err instanceof Error ? err.message : "Could not cancel invitation.");
    },
  });
}

export function useAcceptInvitationMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (invitationId: number) => invitationsApi.acceptInvitation(invitationId),
    onSuccess: async (accepted) => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.invitations.all }),
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.workspace(accepted.projectId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.detail(accepted.projectId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.all }),
        queryClient.invalidateQueries({ queryKey: queryKeys.dashboards.all }),
        queryClient.invalidateQueries({ queryKey: queryKeys.notifications.all }),
      ]);
      toast.success(`You joined "${accepted.projectTitle}" as ${accepted.proposedRole || "Member"}!`);
    },
    onError: (err: unknown) => {
      toast.error(err instanceof Error ? err.message : "Could not accept invitation.");
    },
  });
}

export function useRejectInvitationMutation() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (invitationId: number) => invitationsApi.rejectInvitation(invitationId),
    onSuccess: async (rejected) => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: queryKeys.invitations.all }),
        queryClient.invalidateQueries({ queryKey: queryKeys.projects.workspace(rejected.projectId) }),
        queryClient.invalidateQueries({ queryKey: queryKeys.dashboards.all }),
        queryClient.invalidateQueries({ queryKey: queryKeys.notifications.all }),
      ]);
      toast.success(`Declined invitation to "${rejected.projectTitle}".`);
    },
    onError: (err: unknown) => {
      toast.error(err instanceof Error ? err.message : "Could not decline invitation.");
    },
  });
}
