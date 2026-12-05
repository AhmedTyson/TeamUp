using TeamUp.Domain.Enums;

namespace TeamUp.Application.Projects;

public sealed record SendProjectInvitationRequest(int StudentId, string? Message = null);

public sealed record BulkSendProjectInvitationRequest(IReadOnlyList<int> StudentIds, string? Message = null);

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
    DateTime? RespondedAt);
