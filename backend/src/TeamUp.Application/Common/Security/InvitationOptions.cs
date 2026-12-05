// Date: 2026-12-06
// Purpose: Configurable operational limits, rate limit, and default expiration window for project invitations/proposals.

using System.ComponentModel.DataAnnotations;

namespace TeamUp.Application.Common.Security;

public sealed class InvitationOptions
{
    public const string SectionName = "Invitations";

    /// <summary>Maximum number of students allowed in a single atomic bulk invitation request.</summary>
    [Range(1, 50)]
    public int MaxBulkInviteSize { get; set; } = 20;

    /// <summary>Default lifetime in days before a pending invitation expires and stops reserving a team seat.</summary>
    [Range(1, 90)]
    public int DefaultExpirationDays { get; set; } = 14;

    /// <summary>Per-user invitation send/bulk-send request quota per rate-limit window.</summary>
    [Range(1, 100000)]
    public int PermitLimitPerMinute { get; set; } = 20;
}
