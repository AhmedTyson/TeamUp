// Date: 2026-12-02
// Purpose: Service contract for sending, querying, accepting, rejecting, and cancelling project invitations.

using TeamUp.Domain.Enums;

namespace TeamUp.Application.Projects;

public interface IProjectInvitationService
{
    Task<ProjectInvitationDto> SendInvitationAsync(
        int actorStudentId,
        int projectId,
        SendProjectInvitationRequest request,
        CancellationToken ct = default);

    Task<IReadOnlyList<ProjectInvitationDto>> SendBulkInvitationsAsync(
        int actorStudentId,
        int projectId,
        BulkSendProjectInvitationRequest request,
        CancellationToken ct = default);

    Task<IReadOnlyList<ProjectInvitationDto>> GetProjectInvitationsAsync(
        int actorStudentId,
        int projectId,
        InvitationStatus? status = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<ProjectInvitationDto>> GetMyInvitationsAsync(
        int studentId,
        InvitationStatus? status = null,
        CancellationToken ct = default);

    Task<int> GetMyPendingCountAsync(
        int studentId,
        CancellationToken ct = default);

    Task<ProjectInvitationDto?> GetMyActiveInvitationForProjectAsync(
        int studentId,
        int projectId,
        CancellationToken ct = default);

    Task<ProjectInvitationDto> AcceptInvitationAsync(
        int studentId,
        int invitationId,
        CancellationToken ct = default);

    Task<ProjectInvitationDto> RejectInvitationAsync(
        int studentId,
        int invitationId,
        CancellationToken ct = default);

    Task<ProjectInvitationDto> CancelInvitationAsync(
        int actorStudentId,
        int projectId,
        int invitationId,
        CancellationToken ct = default);
}
