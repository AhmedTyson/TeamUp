using System.Data;
using Microsoft.EntityFrameworkCore;
using TeamUp.Application.Common.Exceptions;
using TeamUp.Application.Common.Interfaces;
using TeamUp.Application.Projects;
using TeamUp.Domain.Common;
using TeamUp.Domain.Entities;
using TeamUp.Domain.Enums;
using TeamUp.Domain.Events;

namespace TeamUp.Application.Services;

public sealed class ProjectInvitationService(IAppDbContext db, TimeProvider? timeProvider = null) : IProjectInvitationService
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    #region Send & Bulk Send

    public async Task<ProjectInvitationDto> SendInvitationAsync(
        int actorStudentId,
        int projectId,
        SendProjectInvitationRequest request,
        CancellationToken ct = default)
    {
        if (request.StudentId <= 0)
            throw new BadRequestException("A valid student ID is required.");
        if (request.Message?.Length > 500)
            throw new BadRequestException("Invitation message cannot exceed 500 characters.");

        try
        {
            return await db.ExecuteInTransactionAsync(IsolationLevel.Serializable, async token =>
            {
                var project = await LoadLockedProjectAsync(projectId, token);
                EnsureCreator(project, actorStudentId);

                if (project.Status != ProjectStatus.Recruiting)
                    throw new ConflictException("This project is not recruiting.");

                var memberCount = await db.ProjectMembers.CountAsync(m => m.ProjectId == projectId, token);
                var pendingInvitationCount = await db.ProjectInvitations.CountAsync(
                    i => i.ProjectId == projectId && i.Status == InvitationStatus.Pending, token);
                if (memberCount + pendingInvitationCount >= project.MaxTeamSize)
                    throw new ConflictException("No available seats remain when accounting for current members and pending invitations.");

                var student = await db.Students.AsNoTracking()
                    .Where(s => s.StudentId == request.StudentId)
                    .Select(s => new { s.StudentId, s.Role, Name = s.FirstName + " " + s.LastName })
                    .FirstOrDefaultAsync(token)
                    ?? throw new NotFoundException("Student not found.");

                if (student.Role == UserRole.PlatformAdmin)
                    throw new BadRequestException("Platform administrators cannot be invited to projects.");

                if (project.CreatorId == request.StudentId ||
                    await db.ProjectMembers.AnyAsync(m => m.ProjectId == projectId && m.StudentId == request.StudentId, token))
                {
                    throw new ConflictException("Student is already a member of this project.");
                }

                if (await db.ProjectApplications.AnyAsync(a =>
                    a.ProjectId == projectId && a.StudentId == request.StudentId &&
                    (a.Status == ApplicationStatus.Pending || a.Status == ApplicationStatus.Accepted), token))
                {
                    throw new ConflictException("Student already has an active application for this project.");
                }

                if (await db.ProjectInvitations.AnyAsync(i =>
                    i.ProjectId == projectId && i.StudentId == request.StudentId && i.Status == InvitationStatus.Pending, token))
                {
                    throw new ConflictException("A pending invitation already exists for this student.");
                }

                var senderName = await db.Students.AsNoTracking()
                    .Where(s => s.StudentId == actorStudentId)
                    .Select(s => s.FirstName + " " + s.LastName)
                    .FirstOrDefaultAsync(token) ?? "Project Owner";

                var now = _time.GetUtcNow().UtcDateTime;
                var trimmedMessage = string.IsNullOrWhiteSpace(request.Message) ? null : request.Message.Trim();

                var invitation = new ProjectInvitation
                {
                    ProjectId = projectId,
                    StudentId = request.StudentId,
                    SenderId = actorStudentId,
                    Message = trimmedMessage,
                    Status = InvitationStatus.Pending,
                    CreatedAt = now
                };

                db.ProjectInvitations.Add(invitation);
                await db.SaveChangesAsync(token);

                invitation.AddDomainEvent(new ProjectInvitationSentDomainEvent(
                    invitation.InvitationId,
                    project.ProjectId,
                    project.Title,
                    invitation.StudentId,
                    actorStudentId,
                    senderName));
                await db.SaveChangesAsync(token);

                return new ProjectInvitationDto(
                    invitation.InvitationId,
                    project.ProjectId,
                    project.Title,
                    project.Description,
                    project.Status,
                    memberCount,
                    project.MaxTeamSize,
                    invitation.StudentId,
                    student.Name,
                    actorStudentId,
                    senderName,
                    invitation.Message,
                    invitation.Status,
                    invitation.CreatedAt,
                    invitation.RespondedAt);
            }, ct);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            throw new ConflictException("A pending invitation already exists for this student.");
        }
    }

    public async Task<IReadOnlyList<ProjectInvitationDto>> SendBulkInvitationsAsync(
        int actorStudentId,
        int projectId,
        BulkSendProjectInvitationRequest request,
        CancellationToken ct = default)
    {
        if (request.StudentIds is null || request.StudentIds.Count == 0)
            throw new BadRequestException("At least one student ID must be provided.");
        if (request.StudentIds.Count > 20)
            throw new BadRequestException("Cannot invite more than 20 students in a single request.");
        if (request.Message?.Length > 500)
            throw new BadRequestException("Invitation message cannot exceed 500 characters.");

        var distinctIds = request.StudentIds.Distinct().ToList();
        if (distinctIds.Any(id => id <= 0))
            throw new BadRequestException("Each student ID must be a positive integer.");

        try
        {
            return await db.ExecuteInTransactionAsync(IsolationLevel.Serializable, async token =>
            {
                var project = await LoadLockedProjectAsync(projectId, token);
                EnsureCreator(project, actorStudentId);

                if (project.Status != ProjectStatus.Recruiting)
                    throw new ConflictException("This project is not recruiting.");

                var memberCount = await db.ProjectMembers.CountAsync(m => m.ProjectId == projectId, token);
                var pendingInvitationCount = await db.ProjectInvitations.CountAsync(
                    i => i.ProjectId == projectId && i.Status == InvitationStatus.Pending, token);
                var openSeats = project.MaxTeamSize - memberCount - pendingInvitationCount;
                if (openSeats <= 0)
                    throw new ConflictException("No available seats remain when accounting for current members and pending invitations.");
                if (distinctIds.Count > openSeats)
                    throw new ConflictException($"Cannot invite {distinctIds.Count} students when only {openSeats} open seat(s) remain (including pending invitations).");

                var students = await db.Students.AsNoTracking()
                    .Where(s => distinctIds.Contains(s.StudentId))
                    .Select(s => new { s.StudentId, s.Role, Name = s.FirstName + " " + s.LastName })
                    .ToDictionaryAsync(s => s.StudentId, token);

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

                var pendingInvitedIds = (await db.ProjectInvitations.AsNoTracking()
                    .Where(i => i.ProjectId == projectId
                        && distinctIds.Contains(i.StudentId)
                        && i.Status == InvitationStatus.Pending)
                    .Select(i => i.StudentId)
                    .ToListAsync(token)).ToHashSet();

                foreach (var sid in distinctIds)
                {
                    if (!students.TryGetValue(sid, out var student))
                        throw new NotFoundException($"Student {sid} was not found.");
                    if (student.Role == UserRole.PlatformAdmin)
                        throw new BadRequestException($"Student {sid} cannot be invited to projects.");
                    if (project.CreatorId == sid || existingMemberIds.Contains(sid))
                        throw new ConflictException($"Student {sid} is already a member of this project.");
                    if (activeApplicantIds.Contains(sid))
                        throw new ConflictException($"Student {sid} already has an active application for this project.");
                    if (pendingInvitedIds.Contains(sid))
                        throw new ConflictException($"A pending invitation already exists for student {sid}.");
                }

                var senderName = await db.Students.AsNoTracking()
                    .Where(s => s.StudentId == actorStudentId)
                    .Select(s => s.FirstName + " " + s.LastName)
                    .FirstOrDefaultAsync(token) ?? "Project Owner";

                var now = _time.GetUtcNow().UtcDateTime;
                var trimmedMessage = string.IsNullOrWhiteSpace(request.Message) ? null : request.Message.Trim();
                var created = new List<ProjectInvitation>(distinctIds.Count);

                foreach (var sid in distinctIds)
                {
                    var invitation = new ProjectInvitation
                    {
                        ProjectId = projectId,
                        StudentId = sid,
                        SenderId = actorStudentId,
                        Message = trimmedMessage,
                        Status = InvitationStatus.Pending,
                        CreatedAt = now
                    };
                    db.ProjectInvitations.Add(invitation);
                    created.Add(invitation);
                }

                await db.SaveChangesAsync(token);

                foreach (var invitation in created)
                {
                    invitation.AddDomainEvent(new ProjectInvitationSentDomainEvent(
                        invitation.InvitationId,
                        project.ProjectId,
                        project.Title,
                        invitation.StudentId,
                        actorStudentId,
                        senderName));
                }

                await db.SaveChangesAsync(token);

                return created
                    .Select(invitation => new ProjectInvitationDto(
                        invitation.InvitationId,
                        project.ProjectId,
                        project.Title,
                        project.Description,
                        project.Status,
                        memberCount,
                        project.MaxTeamSize,
                        invitation.StudentId,
                        students[invitation.StudentId].Name,
                        actorStudentId,
                        senderName,
                        invitation.Message,
                        invitation.Status,
                        invitation.CreatedAt,
                        invitation.RespondedAt))
                    .ToList();
            }, ct);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            throw new ConflictException("One or more students already have a pending invitation for this project.");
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

        if (status.HasValue)
        {
            if (!Enum.IsDefined(status.Value))
                throw new BadRequestException("Invalid invitation status.");
            query = query.Where(i => i.Status == status.Value);
        }

        return await ProjectInvitationProjection(query)
            .OrderByDescending(i => i.CreatedAt)
            .ThenByDescending(i => i.InvitationId)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ProjectInvitationDto>> GetMyInvitationsAsync(
        int studentId,
        InvitationStatus? status = null,
        CancellationToken ct = default)
    {
        var query = db.ProjectInvitations.AsNoTracking()
            .Where(i => i.StudentId == studentId);

        if (status.HasValue)
        {
            if (!Enum.IsDefined(status.Value))
                throw new BadRequestException("Invalid invitation status.");
            query = query.Where(i => i.Status == status.Value);
        }

        return await ProjectInvitationProjection(query)
            .OrderByDescending(i => i.CreatedAt)
            .ThenByDescending(i => i.InvitationId)
            .ToListAsync(ct);
    }

    #endregion

    #region Lifecycle Actions (Accept / Reject / Cancel)

    public async Task<ProjectInvitationDto> AcceptInvitationAsync(
        int studentId,
        int invitationId,
        CancellationToken ct = default)
    {
        return await db.ExecuteInTransactionAsync(IsolationLevel.Serializable, async token =>
        {
            var invitation = await db.ProjectInvitations
                .Include(i => i.Student)
                .Include(i => i.Sender)
                .FirstOrDefaultAsync(i => i.InvitationId == invitationId, token)
                ?? throw new NotFoundException("Invitation not found.");

            if (invitation.StudentId != studentId)
                throw new ForbiddenException("You can only accept invitations addressed to you.");

            if (invitation.Status != InvitationStatus.Pending)
                throw new ConflictException("Only pending invitations can be accepted.");

            var project = await LoadLockedProjectAsync(invitation.ProjectId, token);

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

            var now = _time.GetUtcNow().UtcDateTime;

            if (existingMembership is null)
            {
                db.ProjectMembers.Add(new ProjectMember
                {
                    ProjectId = project.ProjectId,
                    StudentId = studentId,
                    Role = "Member",
                    JoinedAt = now
                });
            }
            else
            {
                existingMembership.DeletedAt = null;
                existingMembership.Role = "Member";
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
            {
                pendingApp.Status = ApplicationStatus.Withdrawn;
            }

            invitation.Status = InvitationStatus.Accepted;
            invitation.RespondedAt = now;

            var studentName = $"{invitation.Student.FirstName} {invitation.Student.LastName}".Trim();
            invitation.AddDomainEvent(new ProjectInvitationRespondedDomainEvent(
                invitation.InvitationId,
                project.ProjectId,
                project.Title,
                studentId,
                studentName,
                invitation.SenderId,
                InvitationStatus.Accepted));

            await db.SaveChangesAsync(token);

            return new ProjectInvitationDto(
                invitation.InvitationId,
                project.ProjectId,
                project.Title,
                project.Description,
                project.Status,
                memberCount + 1,
                project.MaxTeamSize,
                invitation.StudentId,
                studentName,
                invitation.SenderId,
                $"{invitation.Sender.FirstName} {invitation.Sender.LastName}".Trim(),
                invitation.Message,
                invitation.Status,
                invitation.CreatedAt,
                invitation.RespondedAt);
        }, ct);
    }

    public async Task<ProjectInvitationDto> RejectInvitationAsync(
        int studentId,
        int invitationId,
        CancellationToken ct = default)
    {
        return await db.ExecuteInTransactionAsync(IsolationLevel.Serializable, async token =>
        {
            var invitation = await db.ProjectInvitations
                .Include(i => i.Student)
                .Include(i => i.Sender)
                .FirstOrDefaultAsync(i => i.InvitationId == invitationId, token)
                ?? throw new NotFoundException("Invitation not found.");

            if (invitation.StudentId != studentId)
                throw new ForbiddenException("You can only reject invitations addressed to you.");

            if (invitation.Status != InvitationStatus.Pending)
                throw new ConflictException("Only pending invitations can be rejected.");

            var project = await LoadLockedProjectAsync(invitation.ProjectId, token);

            invitation.Status = InvitationStatus.Rejected;
            invitation.RespondedAt = _time.GetUtcNow().UtcDateTime;

            var studentName = $"{invitation.Student.FirstName} {invitation.Student.LastName}".Trim();
            invitation.AddDomainEvent(new ProjectInvitationRespondedDomainEvent(
                invitation.InvitationId,
                project.ProjectId,
                project.Title,
                studentId,
                studentName,
                invitation.SenderId,
                InvitationStatus.Rejected));

            await db.SaveChangesAsync(token);

            var memberCount = await db.ProjectMembers.CountAsync(m => m.ProjectId == project.ProjectId, token);

            return new ProjectInvitationDto(
                invitation.InvitationId,
                project.ProjectId,
                project.Title,
                project.Description,
                project.Status,
                memberCount,
                project.MaxTeamSize,
                invitation.StudentId,
                studentName,
                invitation.SenderId,
                $"{invitation.Sender.FirstName} {invitation.Sender.LastName}".Trim(),
                invitation.Message,
                invitation.Status,
                invitation.CreatedAt,
                invitation.RespondedAt);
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
                .Include(i => i.Student)
                .Include(i => i.Sender)
                .FirstOrDefaultAsync(i => i.InvitationId == invitationId && i.ProjectId == projectId, token)
                ?? throw new NotFoundException("Invitation not found.");

            if (invitation.Status != InvitationStatus.Pending)
                throw new ConflictException("Only pending invitations can be cancelled.");

            invitation.Status = InvitationStatus.Cancelled;
            invitation.RespondedAt = _time.GetUtcNow().UtcDateTime;

            await db.SaveChangesAsync(token);

            var memberCount = await db.ProjectMembers.CountAsync(m => m.ProjectId == projectId, token);

            return new ProjectInvitationDto(
                invitation.InvitationId,
                project.ProjectId,
                project.Title,
                project.Description,
                project.Status,
                memberCount,
                project.MaxTeamSize,
                invitation.StudentId,
                $"{invitation.Student.FirstName} {invitation.Student.LastName}".Trim(),
                invitation.SenderId,
                $"{invitation.Sender.FirstName} {invitation.Sender.LastName}".Trim(),
                invitation.Message,
                invitation.Status,
                invitation.CreatedAt,
                invitation.RespondedAt);
        }, ct);
    }

    #endregion

    #region Helpers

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

    private static IQueryable<ProjectInvitationDto> ProjectInvitationProjection(IQueryable<ProjectInvitation> query) =>
        query.Select(i => new ProjectInvitationDto(
            i.InvitationId,
            i.ProjectId,
            i.Project.Title,
            i.Project.Description,
            i.Project.Status,
            i.Project.Members.Count(m => m.DeletedAt == null),
            i.Project.MaxTeamSize,
            i.StudentId,
            i.Student.FirstName + " " + i.Student.LastName,
            i.SenderId,
            i.Sender.FirstName + " " + i.Sender.LastName,
            i.Message,
            i.Status,
            i.CreatedAt,
            i.RespondedAt));

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        var msg = ex.InnerException?.Message ?? ex.Message;
        return msg.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("duplicate", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("IX_ProjectInvitation_ProjectId_StudentId", StringComparison.OrdinalIgnoreCase);
    }

    #endregion
}
