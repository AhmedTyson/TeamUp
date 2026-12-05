// Date: 2026-12-02
// Purpose: Request and response DTO contracts for project invitations / proposals.

using TeamUp.Domain.Enums;

namespace TeamUp.Application.Projects;

public sealed record SendProjectInvitationRequest(
    int StudentId,
    string? Message = null,
    string? ProposedRole = null,
    int? ExpiresInDays = null);

public sealed record BulkSendProjectInvitationRequest(
    IReadOnlyList<int> StudentIds,
    string? Message = null,
    string? ProposedRole = null,
    int? ExpiresInDays = null);

public sealed record ProjectInvitationDto(
    int InvitationId,
    int ProjectId,
    string ProjectTitle,
    string ProjectDescription,
    ProjectStatus ProjectStatus,
    int CurrentMemberCount,
    int MaxTeamSize,
    int StudentId,
    string StudentName,
    int SenderId,
    string SenderName,
    string? Message,
    InvitationStatus Status,
    DateTime CreatedAt,
    DateTime? RespondedAt,
    string ProposedRole = "Member",
    DateTime? ExpiresAt = null,
    string? StudentPhotoUrl = null,
    string? SenderPhotoUrl = null,
    string? ProjectCoverImageUrl = null,
    string? StudentFacultyName = null,
    string? StudentUniversityName = null,
    bool IsExpired = false);
