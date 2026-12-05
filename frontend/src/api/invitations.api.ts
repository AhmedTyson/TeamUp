/**
 * @date 2026-12-06
 * @purpose Typed API client and DTOs for Project Invitations (student proposals inbox and creator invite/bulk-invite/cancel flows).
 */
import { apiClient, unwrapApiResponse } from "./client";
import { API_ENDPOINTS } from "./endpoints";
import type { InvitationStatus, ProjectStatus } from "./enums";
import type { ApiResponse } from "./types";

export interface ProjectInvitationDto {
  invitationId: number;
  projectId: number;
  projectTitle: string;
  projectDescription: string;
  projectStatus: ProjectStatus;
  currentMemberCount: number;
  maxTeamSize: number;
  studentId: number;
  studentName: string;
  senderId: number;
  senderName: string;
  message: string | null;
  status: InvitationStatus;
  createdAt: string;
  respondedAt: string | null;
  proposedRole: string;
  expiresAt: string | null;
  studentPhotoUrl: string | null;
  senderPhotoUrl: string | null;
  projectCoverImageUrl: string | null;
  studentFacultyName: string | null;
  studentUniversityName: string | null;
  isExpired: boolean;
}

export interface SendProjectInvitationPayload {
  studentId: number;
  message?: string | null;
  proposedRole?: string | null;
  expiresInDays?: number | null;
}

export interface BulkSendProjectInvitationPayload {
  studentIds: number[];
  message?: string | null;
  proposedRole?: string | null;
  expiresInDays?: number | null;
}

export const invitationsApi = {
  async getMyInvitations(
    status?: InvitationStatus | "",
    signal?: AbortSignal,
  ): Promise<ProjectInvitationDto[]> {
    const res = await apiClient.get<ApiResponse<ProjectInvitationDto[]>>(
      API_ENDPOINTS.invitations.mine,
      {
        params: status ? { status } : undefined,
        signal,
      },
    );
    return unwrapApiResponse(res);
  },

  async getMyPendingCount(signal?: AbortSignal): Promise<number> {
    const res = await apiClient.get<ApiResponse<number>>(
      API_ENDPOINTS.invitations.myPendingCount,
      { signal },
    );
    return unwrapApiResponse(res);
  },

  async acceptInvitation(invitationId: number): Promise<ProjectInvitationDto> {
    const res = await apiClient.post<ApiResponse<ProjectInvitationDto>>(
      API_ENDPOINTS.invitations.accept(invitationId),
    );
    return unwrapApiResponse(res);
  },

  async rejectInvitation(invitationId: number): Promise<ProjectInvitationDto> {
    const res = await apiClient.post<ApiResponse<ProjectInvitationDto>>(
      API_ENDPOINTS.invitations.reject(invitationId),
    );
    return unwrapApiResponse(res);
  },

  async getProjectInvitations(
    projectId: number,
    status?: InvitationStatus | "",
    signal?: AbortSignal,
  ): Promise<ProjectInvitationDto[]> {
    const res = await apiClient.get<ApiResponse<ProjectInvitationDto[]>>(
      API_ENDPOINTS.projects.invitations(projectId),
      {
        params: status ? { status } : undefined,
        signal,
      },
    );
    return unwrapApiResponse(res);
  },

  async sendInvitation(
    projectId: number,
    payload: SendProjectInvitationPayload,
  ): Promise<ProjectInvitationDto> {
    const res = await apiClient.post<ApiResponse<ProjectInvitationDto>>(
      API_ENDPOINTS.projects.invitations(projectId),
      payload,
    );
    return unwrapApiResponse(res);
  },

  async sendBulkInvitations(
    projectId: number,
    payload: BulkSendProjectInvitationPayload,
  ): Promise<ProjectInvitationDto[]> {
    const res = await apiClient.post<ApiResponse<ProjectInvitationDto[]>>(
      API_ENDPOINTS.projects.invitationsBulk(projectId),
      payload,
    );
    return unwrapApiResponse(res);
  },

  async cancelInvitation(projectId: number, invitationId: number): Promise<ProjectInvitationDto> {
    const res = await apiClient.delete<ApiResponse<ProjectInvitationDto>>(
      API_ENDPOINTS.projects.invitation(projectId, invitationId),
    );
    return unwrapApiResponse(res);
  },
};
