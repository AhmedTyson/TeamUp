// Date: 2026-12-02
// Purpose: Concurrency-safe service for project invitations/proposals using consistent Project->ProjectInvitation lock ordering, seat reservation with expiration handling, and batched post-commit notifications.

using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeamUp.Application.Common;
using TeamUp.Application.Common.Exceptions;
using TeamUp.Application.Common.Images;
using TeamUp.Application.Common.Interfaces;
using TeamUp.Application.Common.Security;
using TeamUp.Application.Projects;
using TeamUp.Domain.Common;
using TeamUp.Domain.Entities;
using TeamUp.Domain.Enums;
using TeamUp.Domain.Events;

namespace TeamUp.Application.Services;

public sealed class ProjectInvitationService(
    IAppDbContext db,
    TimeProvider? timeProvider = null,
    IOptions<InvitationOptions>? invitationOptions = null) : IProjectInvitationService
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly InvitationOptions _options = invitationOptions?.Value ?? new InvitationOptions();

    #region Send & Bulk Send

    public async Task<ProjectInvitationDto> SendInvitationAsync(
        int actorStudentId,
        int projectId,
        SendProjectInvitationRequest request,
        CancellationToken ct = default)
    {
        if (request.StudentId <= 0)
            throw new BadRequestException("A valid student ID is required.");

        var created = await SendInvitationsCoreAsync(
            actorStudentId,
            projectId,
            [request.StudentId],
            request.Message,
            request.ProposedRole,
            request.ExpiresInDays,
            isBulk: false,
            ct);

        return created[0];
    }

    public async Task<IReadOnlyList<ProjectInvitationDto>> SendBulkInvitationsAsync(
        int actorStudentId,
        int projectId,
        BulkSendProjectInvitationRequest request,
        CancellationToken ct = default)
    {
        var maxBulk = _options.MaxBulkInviteSize is >= 1 and <= 50 ? _options.MaxBulkInviteSize : 20;
        if (request.StudentIds is null || request.StudentIds.Count == 0)
            throw new BadRequestException("At least one student ID must be provided.");
        if (request.StudentIds.Count > maxBulk)
            throw new BadRequestException($"Cannot invite more than {maxBulk} students in a single request.");

        var distinctIds = request.StudentIds.Distinct().ToList();
        if (distinctIds.Any(id => id <= 0))
            throw new BadRequestException("Each student ID must be a positive integer.");

        return await SendInvitationsCoreAsync(
            actorStudentId,
            projectId,
            distinctIds,
            request.Message,
            request.ProposedRole,
            request.ExpiresInDays,
            isBulk: true,
            ct);
    }

    private async Task<IReadOnlyList<ProjectInvitationDto>> SendInvitationsCoreAsync(
        int actorStudentId,
        int projectId,
        List<int> distinctIds,
        string? message,
        string? proposedRole,
        int? expiresInDays,
        bool isBulk,
        CancellationToken ct)
    {
        if (message?.Length > 500)
            throw new BadRequestException("Invitation message cannot exceed 500 characters.");

        var normalizedRole = string.IsNullOrWhiteSpace(proposedRole) ? "Member" : proposedRole.Trim();
        if (normalizedRole.Length > 60)
            throw new BadRequestException("Proposed role cannot exceed 60 characters.");

        var defaultDays = _options.DefaultExpirationDays is >= 1 and <= 90 ? _options.DefaultExpirationDays : 14;
        var effectiveDays = expiresInDays ?? defaultDays;
        if (effectiveDays is < 1 or > 90)
            throw new BadRequestException("Invitation expiration must be between 1 and 90 days.");

        var trimmedMessage = string.IsNullOrWhiteSpace(message) ? null : message.Trim();

        try
        {
            return await db.ExecuteInTransactionAsync(IsolationLevel.Serializable, async token =>
            {
                var now = _time.GetUtcNow().UtcDateTime;
                var expiresAt = now.AddDays(effectiveDays);

                // Consistent lock acquisition order: ALWAYS lock Project first before touching ProjectInvitation.
                var project = await LoadLockedProjectAsync(projectId, token);
                EnsureCreator(project, actorStudentId);

                if (project.Status != ProjectStatus.Recruiting)
                    throw new ConflictException("This project is not recruiting.");

                var memberCount = await db.ProjectMembers.CountAsync(m => m.ProjectId == projectId, token);
                var activePendingCount = await db.ProjectInvitations.CountAsync(
                    i => i.ProjectId == projectId
                        && i.Status == InvitationStatus.Pending
                        && (i.ExpiresAt == null || i.ExpiresAt > now),
                    token);

                var openSeats = project.MaxTeamSize - memberCount - activePendingCount;
                if (openSeats <= 0)
                    throw new ConflictException("No available seats remain when accounting for current members and pending invitations.");
                if (distinctIds.Count > openSeats)
                    throw new ConflictException($"Cannot invite {distinctIds.Count} students when only {openSeats} open seat(s) remain (including pending invitations).");

                var allStudentIds = distinctIds.Append(actorStudentId).Distinct().ToList();
                var profiles = await LoadStudentProfilesAsync(allStudentIds, token);

                var existingMemberIds = (await db.ProjectMembers.AsNoTracking()
                    .Where(m => m.ProjectId == projectId && distinctIds.Contains(m.StudentId))
                    .Select(m => m.StudentId)
                    .ToListAsync(token)).ToHashSet();

                var activeApplicantIds = (await db.ProjectApplications.AsNoTracking()
                    .Where(a => a.ProjectId == projectId
                        && distinctIds.Contains(a.StudentId)
                        && (a.Status == ApplicationStatus.Pending || a.Status == ApplicationStatus.Accepted))
                    .Select(a => a.StudentId)
                    .ToListAsync(token)).ToHashSet();

                var existingPendingRows = await db.ProjectInvitations
                    .Where(i => i.ProjectId == projectId
                        && distinctIds.Contains(i.StudentId)
                        && i.Status == InvitationStatus.Pending)
                    .ToListAsync(token);

                var activePendingStudentIds = new HashSet<int>();
                var expiredPendingRows = new List<ProjectInvitation>();
                foreach (var row in existingPendingRows)
                {
                    if (row.ExpiresAt.HasValue && row.ExpiresAt.Value <= now)
                        expiredPendingRows.Add(row);
                    else
                        activePendingStudentIds.Add(row.StudentId);
                }

                foreach (var sid in distinctIds)
                {
                    if (!profiles.TryGetValue(sid, out var student))
                        throw new NotFoundException(isBulk ? "One or more selected students were not found." : "Student not found.");

                    var label = isBulk ? student.FullName : "Student";
                    if (student.Role == UserRole.PlatformAdmin)
                        throw new BadRequestException(isBulk
                            ? $"{student.FullName} cannot be invited to projects."
                            : "Platform administrators cannot be invited to projects.");
                    if (project.CreatorId == sid || existingMemberIds.Contains(sid))
                        throw new ConflictException($"{label} is already a member of this project.");
                    if (activeApplicantIds.Contains(sid))
                        throw new ConflictException($"{label} already has an active application for this project.");
                    if (activePendingStudentIds.Contains(sid))
                        throw new ConflictException(isBulk
                            ? $"A pending invitation already exists for {student.FullName}."
                            : "A pending invitation already exists for this student.");
                }

                // Release filtered unique index slots for expired pending invitations before inserting fresh ones.
                if (expiredPendingRows.Count > 0)
                {
                    foreach (var expired in expiredPendingRows)
                    {
                        expired.Status = InvitationStatus.Cancelled;
                        expired.RespondedAt = now;
                    }
                    await db.SaveChangesAsync(token);
                }

                var sender = profiles.TryGetValue(actorStudentId, out var senderProfile)
                    ? senderProfile
                    : new StudentProfileSummary(actorStudentId, UserRole.Student, "Project Owner", null, null, null);

                var created = new List<ProjectInvitation>(distinctIds.Count);
                foreach (var sid in distinctIds)
                {
                    var invitation = new ProjectInvitation
                    {
                        ProjectId = projectId,
                        StudentId = sid,
                        SenderId = actorStudentId,
                        ProposedRole = normalizedRole,
                        Message = trimmedMessage,
                        Status = InvitationStatus.Pending,
                        CreatedAt = now,
                        ExpiresAt = expiresAt
                    };
                    db.ProjectInvitations.Add(invitation);
                    created.Add(invitation);
                }

                await db.SaveChangesAsync(token);

                if (created.Count == 1 && !isBulk)
                {
                    var single = created[0];
                    single.AddDomainEvent(new ProjectInvitationSentDomainEvent(
                        single.InvitationId,
                        project.ProjectId,
                        project.Title,
                        single.StudentId,
                        actorStudentId,
                        sender.FullName,
                        normalizedRole));
                }
                else
                {
                    created[0].AddDomainEvent(new ProjectInvitationsBulkSentDomainEvent(
                        project.ProjectId,
                        project.Title,
                        actorStudentId,
                        sender.FullName,
                        normalizedRole,
                        created.Select(i => i.StudentId).ToList()));
                }

                // Enqueues deferred post-commit domain events (zero SQL writes since no properties changed).
                await db.SaveChangesAsync(token);

                return created
                    .Select(inv => MapToDto(inv, project, memberCount, profiles[inv.StudentId], sender, now))
                    .ToList();
            }, ct);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            throw new ConflictException(isBulk
                ? "One or more students already have a pending invitation for this project."
                : "A pending invitation already exists for this student.");
        }
    }

    #endregion

    #region Queries

    public async Task<IReadOnlyList<ProjectInvitationDto>> GetProjectInvitationsAsync(
        int actorStudentId,
        int projectId,
        InvitationStatus? status = null,
        CancellationToken ct = default)
    {
        var project = await db.Projects.AsNoTracking()
            .Where(p => p.ProjectId == projectId)
            .Select(p => new { p.ProjectId, p.CreatorId })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Project not found.");

        if (project.CreatorId != actorStudentId)
            throw new ForbiddenException("Only the project creator can view project invitations.");

        var query = db.ProjectInvitations.AsNoTracking()
            .Where(i => i.ProjectId == projectId);

        query = ApplyStatusFilter(query, status);

        return await ExecuteInvitationQueryAsync(query, ct);
    }

    public async Task<IReadOnlyList<ProjectInvitationDto>> GetMyInvitationsAsync(
        int studentId,
        InvitationStatus? status = null,
        CancellationToken ct = default)
    {
        var query = db.ProjectInvitations.AsNoTracking()
            .Where(i => i.StudentId == studentId);

        query = ApplyStatusFilter(query, status);

        return await ExecuteInvitationQueryAsync(query, ct);
    }

    public Task<int> GetMyPendingCountAsync(int studentId, CancellationToken ct = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        return db.ProjectInvitations.AsNoTracking()
            .CountAsync(i => i.StudentId == studentId
                && i.Status == InvitationStatus.Pending
                && (i.ExpiresAt == null || i.ExpiresAt > now), ct);
    }

    public async Task<ProjectInvitationDto?> GetMyActiveInvitationForProjectAsync(
        int studentId,
        int projectId,
        CancellationToken ct = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var query = db.ProjectInvitations.AsNoTracking()
            .Where(i => i.ProjectId == projectId
                && i.StudentId == studentId
                && i.Status == InvitationStatus.Pending
                && (i.ExpiresAt == null || i.ExpiresAt > now));

        var list = await ExecuteInvitationQueryAsync(query.Take(1), ct);
        return list.Count > 0 ? list[0] : null;
    }

    #endregion

    #region Lifecycle Actions (Accept / Reject / Cancel)

    public async Task<ProjectInvitationDto> AcceptInvitationAsync(
        int studentId,
        int invitationId,
        CancellationToken ct = default)
    {
        // Resolve immutable ProjectId OUTSIDE the Serializable tx so we never hold a ProjectInvitation lock before Project (prevents SQL Server deadlocks).
        var projectId = await db.ProjectInvitations.AsNoTracking()
            .Where(i => i.InvitationId == invitationId)
            .Select(i => (int?)i.ProjectId)
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Invitation not found.");

        return await db.ExecuteInTransactionAsync(IsolationLevel.Serializable, async token =>
        {
            var project = await LoadLockedProjectAsync(projectId, token);

            var invitation = await db.ProjectInvitations
                .FirstOrDefaultAsync(i => i.InvitationId == invitationId && i.ProjectId == projectId, token)
                ?? throw new NotFoundException("Invitation not found.");

            if (invitation.StudentId != studentId)
                throw new ForbiddenException("You can only accept invitations addressed to you.");

            if (invitation.Status != InvitationStatus.Pending)
                throw new ConflictException("Only pending invitations can be accepted.");

            var now = _time.GetUtcNow().UtcDateTime;
            if (invitation.ExpiresAt.HasValue && invitation.ExpiresAt.Value <= now)
                throw new ConflictException("This invitation has expired.");

            if (project.Status != ProjectStatus.Recruiting)
                throw new ConflictException("This project is no longer recruiting.");

            var memberCount = await db.ProjectMembers.CountAsync(m => m.ProjectId == project.ProjectId, token);
            if (memberCount >= project.MaxTeamSize)
                throw new ConflictException("The project has reached its maximum team size.");

            var existingMembership = await db.ProjectMembers
                .IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                .FirstOrDefaultAsync(m => m.ProjectId == project.ProjectId && m.StudentId == studentId, token);

            if (existingMembership is not null && existingMembership.DeletedAt is null)
                throw new ConflictException("You are already a member of this project.");

            var assignedRole = string.IsNullOrWhiteSpace(invitation.ProposedRole) ? "Member" : invitation.ProposedRole.Trim();

            if (existingMembership is null)
            {
                db.ProjectMembers.Add(new ProjectMember
                {
                    ProjectId = project.ProjectId,
                    StudentId = studentId,
                    Role = assignedRole,
                    JoinedAt = now
                });
            }
            else
            {
                existingMembership.DeletedAt = null;
                existingMembership.Role = assignedRole;
                existingMembership.JoinedAt = now;
            }

            // Withdraw any pending application from the same student without soft-deleting it,
            // preserving full application history while keeping recruitment state consistent.
            var pendingApp = await db.ProjectApplications
                .FirstOrDefaultAsync(a =>
                    a.ProjectId == project.ProjectId &&
                    a.StudentId == studentId &&
                    a.Status == ApplicationStatus.Pending, token);

            if (pendingApp is not null)
                pendingApp.Status = ApplicationStatus.Withdrawn;

            invitation.Status = InvitationStatus.Accepted;
            invitation.RespondedAt = now;

            var profiles = await LoadStudentProfilesAsync([invitation.StudentId, invitation.SenderId], token);
            var studentProfile = profiles[invitation.StudentId];
            var senderProfile = profiles[invitation.SenderId];

            invitation.AddDomainEvent(new ProjectInvitationRespondedDomainEvent(
                invitation.InvitationId,
                project.ProjectId,
                project.Title,
                studentId,
                studentProfile.FullName,
                invitation.SenderId,
                InvitationStatus.Accepted));

            await db.SaveChangesAsync(token);

            return MapToDto(invitation, project, memberCount + 1, studentProfile, senderProfile, now);
        }, ct);
    }

    public async Task<ProjectInvitationDto> RejectInvitationAsync(
        int studentId,
        int invitationId,
        CancellationToken ct = default)
    {
        // Resolve immutable ProjectId OUTSIDE the Serializable tx to preserve Project -> ProjectInvitation lock order.
        var projectId = await db.ProjectInvitations.AsNoTracking()
            .Where(i => i.InvitationId == invitationId)
            .Select(i => (int?)i.ProjectId)
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Invitation not found.");

        return await db.ExecuteInTransactionAsync(IsolationLevel.Serializable, async token =>
        {
            var project = await LoadLockedProjectAsync(projectId, token);

            var invitation = await db.ProjectInvitations
                .FirstOrDefaultAsync(i => i.InvitationId == invitationId && i.ProjectId == projectId, token)
                ?? throw new NotFoundException("Invitation not found.");

            if (invitation.StudentId != studentId)
                throw new ForbiddenException("You can only reject invitations addressed to you.");

            if (invitation.Status != InvitationStatus.Pending)
                throw new ConflictException("Only pending invitations can be rejected.");

            var now = _time.GetUtcNow().UtcDateTime;
            invitation.Status = InvitationStatus.Rejected;
            invitation.RespondedAt = now;

            var profiles = await LoadStudentProfilesAsync([invitation.StudentId, invitation.SenderId], token);
            var studentProfile = profiles[invitation.StudentId];
            var senderProfile = profiles[invitation.SenderId];

            invitation.AddDomainEvent(new ProjectInvitationRespondedDomainEvent(
                invitation.InvitationId,
                project.ProjectId,
                project.Title,
                studentId,
                studentProfile.FullName,
                invitation.SenderId,
                InvitationStatus.Rejected));

            await db.SaveChangesAsync(token);

            var memberCount = await db.ProjectMembers.CountAsync(m => m.ProjectId == project.ProjectId, token);
            return MapToDto(invitation, project, memberCount, studentProfile, senderProfile, now);
        }, ct);
    }

    public async Task<ProjectInvitationDto> CancelInvitationAsync(
        int actorStudentId,
        int projectId,
        int invitationId,
        CancellationToken ct = default)
    {
        return await db.ExecuteInTransactionAsync(IsolationLevel.Serializable, async token =>
        {
            var project = await LoadLockedProjectAsync(projectId, token);
            EnsureCreator(project, actorStudentId);

            var invitation = await db.ProjectInvitations
                .FirstOrDefaultAsync(i => i.InvitationId == invitationId && i.ProjectId == projectId, token)
                ?? throw new NotFoundException("Invitation not found.");

            if (invitation.Status != InvitationStatus.Pending)
                throw new ConflictException("Only pending invitations can be cancelled.");

            var now = _time.GetUtcNow().UtcDateTime;
            invitation.Status = InvitationStatus.Cancelled;
            invitation.RespondedAt = now;

            var profiles = await LoadStudentProfilesAsync([invitation.StudentId, invitation.SenderId], token);
            var studentProfile = profiles[invitation.StudentId];
            var senderProfile = profiles[invitation.SenderId];

            invitation.AddDomainEvent(new ProjectInvitationCancelledDomainEvent(
                invitation.InvitationId,
                project.ProjectId,
                project.Title,
                invitation.StudentId,
                actorStudentId,
                senderProfile.FullName));

            await db.SaveChangesAsync(token);

            var memberCount = await db.ProjectMembers.CountAsync(m => m.ProjectId == projectId, token);
            return MapToDto(invitation, project, memberCount, studentProfile, senderProfile, now);
        }, ct);
    }

    #endregion

    #region Helpers & Mapping

    private sealed record StudentProfileSummary(
        int StudentId,
        UserRole Role,
        string FullName,
        string? PhotoUrl,
        string? FacultyName,
        string? UniversityName);

    private async Task<Dictionary<int, StudentProfileSummary>> LoadStudentProfilesAsync(
        IReadOnlyCollection<int> studentIds,
        CancellationToken ct)
    {
        var distinct = studentIds.Distinct().ToArray();
        var rows = await db.Students.AsNoTracking()
            .Where(s => distinct.Contains(s.StudentId))
            .Select(s => new
            {
                s.StudentId,
                s.Role,
                s.FirstName,
                s.LastName,
                s.AffiliationType,
                s.City,
                PhotoUrl = s.Profile != null ? s.Profile.PhotoUrl : null,
                FacultyName = s.Faculty != null ? s.Faculty.Name : null,
                UniversityName = s.Faculty != null ? s.Faculty.University.Name : null
            })
            .ToListAsync(ct);

        return rows.ToDictionary(
            s => s.StudentId,
            s => new StudentProfileSummary(
                s.StudentId,
                s.Role,
                $"{s.FirstName} {s.LastName}".Trim(),
                s.PhotoUrl,
                s.FacultyName ?? AffiliationFormatting.FormatAffiliationLabel(s.AffiliationType),
                s.UniversityName ?? (string.IsNullOrWhiteSpace(s.City) ? "Egypt Open Community" : $"{s.City.Trim()} Community")));
    }

    private async Task<IReadOnlyList<ProjectInvitationDto>> ExecuteInvitationQueryAsync(
        IQueryable<ProjectInvitation> query,
        CancellationToken ct)
    {
        var now = _time.GetUtcNow().UtcDateTime;

        // Order BEFORE projecting to anonymous type so EF Core translates ORDER BY cleanly on SQL Server and SQLite.
        var rows = await query
            .OrderByDescending(i => i.CreatedAt)
            .ThenByDescending(i => i.InvitationId)
            .Take(200)
            .Select(i => new
            {
                i.InvitationId,
                i.ProjectId,
                ProjectTitle = i.Project.Title,
                ProjectDescription = i.Project.Description,
                ProjectStatus = i.Project.Status,
                ProjectCoverImageUrl = i.Project.CoverImageUrl,
                CurrentMemberCount = i.Project.Members.Count(m => m.DeletedAt == null),
                i.Project.MaxTeamSize,
                i.StudentId,
                StudentFirstName = i.Student.FirstName,
                StudentLastName = i.Student.LastName,
                StudentAffiliation = i.Student.AffiliationType,
                StudentCity = i.Student.City,
                StudentPhotoUrl = i.Student.Profile != null ? i.Student.Profile.PhotoUrl : null,
                StudentFacultyName = i.Student.Faculty != null ? i.Student.Faculty.Name : null,
                StudentUniversityName = i.Student.Faculty != null ? i.Student.Faculty.University.Name : null,
                i.SenderId,
                SenderFirstName = i.Sender.FirstName,
                SenderLastName = i.Sender.LastName,
                SenderPhotoUrl = i.Sender.Profile != null ? i.Sender.Profile.PhotoUrl : null,
                i.ProposedRole,
                i.Message,
                i.Status,
                i.CreatedAt,
                i.ExpiresAt,
                i.RespondedAt
            })
            .ToListAsync(ct);

        return rows.Select(r => new ProjectInvitationDto(
            r.InvitationId,
            r.ProjectId,
            r.ProjectTitle,
            r.ProjectDescription,
            r.ProjectStatus,
            r.CurrentMemberCount,
            r.MaxTeamSize,
            r.StudentId,
            $"{r.StudentFirstName} {r.StudentLastName}".Trim(),
            r.SenderId,
            $"{r.SenderFirstName} {r.SenderLastName}".Trim(),
            r.Message,
            r.Status,
            r.CreatedAt,
            r.RespondedAt,
            r.ProposedRole,
            r.ExpiresAt,
            r.StudentPhotoUrl,
            r.SenderPhotoUrl,
            r.ProjectCoverImageUrl ?? DefaultCoverCatalog.UrlFor($"project:{r.ProjectId}"),
            r.StudentFacultyName ?? AffiliationFormatting.FormatAffiliationLabel(r.StudentAffiliation),
            r.StudentUniversityName ?? (string.IsNullOrWhiteSpace(r.StudentCity) ? "Egypt Open Community" : $"{r.StudentCity.Trim()} Community"),
            r.Status == InvitationStatus.Pending && r.ExpiresAt.HasValue && r.ExpiresAt.Value <= now)).ToList();
    }

    private static IQueryable<ProjectInvitation> ApplyStatusFilter(IQueryable<ProjectInvitation> query, InvitationStatus? status)
    {
        if (!status.HasValue)
            return query;
        if (!Enum.IsDefined(status.Value))
            throw new BadRequestException("Invalid invitation status.");
        return query.Where(i => i.Status == status.Value);
    }

    private static ProjectInvitationDto MapToDto(
        ProjectInvitation invitation,
        Project project,
        int memberCount,
        StudentProfileSummary student,
        StudentProfileSummary sender,
        DateTime now) =>
        new(
            invitation.InvitationId,
            project.ProjectId,
            project.Title,
            project.Description,
            project.Status,
            memberCount,
            project.MaxTeamSize,
            invitation.StudentId,
            student.FullName,
            invitation.SenderId,
            sender.FullName,
            invitation.Message,
            invitation.Status,
            invitation.CreatedAt,
            invitation.RespondedAt,
            invitation.ProposedRole,
            invitation.ExpiresAt,
            student.PhotoUrl,
            sender.PhotoUrl,
            project.CoverImageUrl ?? DefaultCoverCatalog.UrlFor($"project:{project.ProjectId}"),
            student.FacultyName,
            student.UniversityName,
            invitation.Status == InvitationStatus.Pending && invitation.ExpiresAt.HasValue && invitation.ExpiresAt.Value <= now);

    private async Task<Project> LoadLockedProjectAsync(int projectId, CancellationToken ct)
    {
        var project = db.Database.ProviderName?.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) == true
            ? await db.Projects
                .FromSql($"SELECT * FROM [Project] WITH (UPDLOCK, ROWLOCK) WHERE [ProjectId] = {projectId} AND [DeletedAt] IS NULL")
                .FirstOrDefaultAsync(ct)
            : await db.Projects.FirstOrDefaultAsync(p => p.ProjectId == projectId, ct);

        return project ?? throw new NotFoundException("Project not found.");
    }

    private static void EnsureCreator(Project project, int studentId)
    {
        if (project.CreatorId != studentId)
            throw new ForbiddenException("Only the project creator can perform this action.");
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        for (var current = ex.InnerException; current is not null; current = current.InnerException)
        {
            var type = current.GetType();
            // SQL Server SqlException.Number: 2601 (duplicate key row), 2627 (unique constraint violation).
            if (type.GetProperty("Number")?.GetValue(current) is int sqlNumber && sqlNumber is 2601 or 2627)
                return true;

            // SQLite SqliteException.SqliteErrorCode: 19 (SQLITE_CONSTRAINT), extended 2067 (UNIQUE) / 1555 (PRIMARYKEY).
            if (type.GetProperty("SqliteErrorCode")?.GetValue(current) is int sqliteCode && sqliteCode == 19)
            {
                var ext = type.GetProperty("SqliteExtendedErrorCode")?.GetValue(current) as int?;
                if (ext is null or 2067 or 1555)
                    return true;
            }
        }

        var msg = ex.InnerException?.Message ?? ex.Message;
        return msg.Contains("IX_ProjectInvitation_ProjectId_StudentId", StringComparison.OrdinalIgnoreCase);
    }

    #endregion
}
