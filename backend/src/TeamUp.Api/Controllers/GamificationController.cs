// Date: 2026-11-21
// Purpose: Gamification score summary, owner/admin-scoped score ledger, manual adjustments, and campus leaderboard endpoints.

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeamUp.Api.Controllers.Common;
using TeamUp.Application.Common;
using TeamUp.Application.Gamification;

namespace TeamUp.Api.Controllers;

[Route("api/v1")]
[Authorize]
public sealed class GamificationController(IGamificationService gamificationService) : BaseApiController
{
    [HttpGet("students/{id:int}/score")]
    [ProducesOk<StudentScoreDto>, ProducesNotFound]
    public async Task<IActionResult> GetStudentScore([FromRoute] int id, CancellationToken ct)
    {
        var result = await gamificationService.GetStudentScoreAsync(id, ct);
        return OkResponse(result);
    }

    [HttpGet("students/{id:int}/score-transactions")]
    [ProducesOk<PagedResult<ScoreTransactionDto>>, ProducesForbidden, ProducesNotFound]
    public async Task<IActionResult> GetScoreTransactions(
        [FromRoute] int id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? cursor = null,
        [FromQuery] string? direction = null,
        CancellationToken ct = default)
    {
        if (CurrentStudentId != id && !User.IsInRole("PlatformAdmin"))
            return Forbid();

        var result = await gamificationService.GetScoreTransactionsAsync(id, new PageRequest(page, pageSize, cursor, direction), ct);
        return OkResponse(result);
    }

    [HttpPost("score-transactions")]
    [Authorize(Roles = "PlatformAdmin")]
    [ProducesCreated<ScoreTransactionDto>]
    [ProducesForbidden, ProducesNotFound]
    public async Task<IActionResult> AddScoreTransaction([FromBody] CreateScoreTransactionRequest request, CancellationToken ct)
    {
        // SEC-07: Admin endpoint always records Manual source type so synthetic adjustments cannot spoof EventAttendance/TaskCompleted history.
        var result = await gamificationService.AddScoreTransactionAsync(
            request.StudentId, request.Points, request.Reason, Domain.Enums.ScoreSourceType.Manual, ct);
        return CreatedResponse(result, "Score transaction created successfully.");
    }

    [HttpGet("gamification/leaderboard")]
    [ProducesOk<PagedResult<LeaderboardEntryDto>>]
    public async Task<IActionResult> GetLeaderboard(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? cursor = null,
        [FromQuery] string? direction = null,
        CancellationToken ct = default)
    {
        var result = await gamificationService.GetLeaderboardAsync(new PageRequest(page, pageSize, cursor, direction), ct);
        return OkResponse(result);
    }
}
