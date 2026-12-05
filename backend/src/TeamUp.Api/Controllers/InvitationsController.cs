// Date: 2026-12-02
// Purpose: Authenticated student endpoints for viewing incoming project invitations, querying active pending count, and accepting or declining proposals.

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeamUp.Api.Controllers.Common;
using TeamUp.Application.Projects;
using TeamUp.Domain.Enums;

namespace TeamUp.Api.Controllers;

[Route("api/v1/invitations")]
[Authorize]
public sealed class InvitationsController(IProjectInvitationService invitationService) : BaseApiController
{
    [HttpGet("mine")]
    [ProducesOk<IReadOnlyList<ProjectInvitationDto>>]
    public async Task<IActionResult> GetMyInvitations(
        [FromQuery] InvitationStatus? status = null,
        CancellationToken ct = default)
    {
        var result = await invitationService.GetMyInvitationsAsync(CurrentStudentId, status, ct);
        return OkResponse(result);
    }

    [HttpGet("mine/pending-count")]
    [ProducesOk<int>]
    public async Task<IActionResult> GetMyPendingCount(CancellationToken ct = default)
    {
        var result = await invitationService.GetMyPendingCountAsync(CurrentStudentId, ct);
        return OkResponse(result);
    }

    [HttpPost("{invitationId:int}/accept")]
    [ProducesOk<ProjectInvitationDto>, ProducesNotFound, ProducesForbidden, ProducesConflict]
    public async Task<IActionResult> AcceptInvitation([FromRoute] int invitationId, CancellationToken ct)
    {
        var result = await invitationService.AcceptInvitationAsync(CurrentStudentId, invitationId, ct);
        return OkResponse(result, "Invitation accepted successfully.");
    }

    [HttpPost("{invitationId:int}/reject")]
    [ProducesOk<ProjectInvitationDto>, ProducesNotFound, ProducesForbidden, ProducesConflict]
    public async Task<IActionResult> RejectInvitation([FromRoute] int invitationId, CancellationToken ct)
    {
        var result = await invitationService.RejectInvitationAsync(CurrentStudentId, invitationId, ct);
        return OkResponse(result, "Invitation rejected successfully.");
    }
}
