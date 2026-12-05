// Date: 2026-12-02
// Purpose: Entity modeling a project invitation/proposal sent by a project creator to a student, supporting seat reservation, optional role proposal, and expiration windows.

using TeamUp.Domain.Common;
using TeamUp.Domain.Enums;

namespace TeamUp.Domain.Entities;

public class ProjectInvitation : BaseEntity
{
    public int InvitationId { get; set; }
    public int ProjectId { get; set; }
    public int StudentId { get; set; }
    public int SenderId { get; set; }
    public string ProposedRole { get; set; } = "Member";
    public string? Message { get; set; }
    public InvitationStatus Status { get; set; } = InvitationStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresAt { get; set; }
    public DateTime? RespondedAt { get; set; }
    public Project Project { get; set; } = null!;
    public Student Student { get; set; } = null!;
    public Student Sender { get; set; } = null!;
}
