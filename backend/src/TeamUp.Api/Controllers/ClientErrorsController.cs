// Date: 2026-12-06
// Purpose: Rate-limited, zero-SaaS frontend error telemetry ingestion endpoint logging sanitized ErrorBoundary reports with X-Correlation-Id (PDF-08b).

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TeamUp.Api.Controllers.Common;

namespace TeamUp.Api.Controllers;

public sealed record ClientErrorReportRequest(
    string? Message,
    string? Route,
    string? ComponentStack = null,
    string? BuildVersion = null);

[Route("api/v1/client-errors")]
public sealed partial class ClientErrorsController(ILogger<ClientErrorsController> logger) : BaseApiController
{
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Frontend error boundary report: route={Route} build={BuildVersion} studentId={StudentId} message={ErrorMessage} stack={ComponentStack}")]
    private static partial void LogClientError(
        ILogger logger,
        string route,
        string buildVersion,
        int? studentId,
        string errorMessage,
        string componentStack);

    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("auth-policy")]
    [RequestSizeLimit(2 * 1024)]
    [EndpointSummary("Accept bounded frontend ErrorBoundary crash telemetry")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public IActionResult Report([FromBody] ClientErrorReportRequest? payload)
    {
        if (payload is null || string.IsNullOrWhiteSpace(payload.Message))
            return Accepted();

        var sanitizedMessage = Sanitize(payload.Message, 300);
        var sanitizedRoute = Sanitize(payload.Route, 160);
        var sanitizedStack = Sanitize(payload.ComponentStack, 500);
        var sanitizedBuild = Sanitize(payload.BuildVersion, 40);
        int? actorId = User.Identity?.IsAuthenticated == true && CurrentStudentId > 0 ? CurrentStudentId : null;

        LogClientError(logger, sanitizedRoute, sanitizedBuild, actorId, sanitizedMessage, sanitizedStack);
        return Accepted();
    }

    private static string Sanitize(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "-";

        var cleaned = value
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " | ", StringComparison.Ordinal)
            .Trim();
        return cleaned.Length <= maxLen ? cleaned : cleaned[..maxLen];
    }
}
