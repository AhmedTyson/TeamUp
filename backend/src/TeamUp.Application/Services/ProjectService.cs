using System.Data;
using Microsoft.EntityFrameworkCore;
using TeamUp.Application.Common;
using TeamUp.Application.Common.Exceptions;
using TeamUp.Application.Common.Images;
using TeamUp.Application.Common.Interfaces;
using TeamUp.Application.Projects;
using TeamUp.Domain.Common;
using TeamUp.Domain.Entities;
using TeamUp.Domain.Enums;
using TeamUp.Domain.Events;

namespace TeamUp.Application.Services;

public sealed class ProjectService(IAppDbContext db, TimeProvider? timeProvider = null) : IProjectService, IProjectSkillService, IProjectMemberService, IProjectTaskService
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    #region Project CRUD

    public async Task<PagedResult<ProjectListItemDto>> GetProjectsAsync(string? keyword, string? status, int? skillId, PageRequest page, CancellationToken ct)
    {
        var query = db.Projects.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = keyword.Trim();
            query = query.Where(p => p.Title.Contains(term) || p.Description.Contains(term));
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<ProjectStatus>(status, true, out var parsed) || !Enum.IsDefined(parsed))
                throw new BadRequestException("Invalid project status.");
            query = query.Where(p => p.Status == parsed);
        }
        if (skillId.HasValue)
            query = query.Where(p => db.ProjectRequiredSkills.Any(s => s.ProjectId == p.ProjectId && s.SkillId == skillId.Value));

        var pageSize = page.SafePageSize;
        var total = await query.CountAsync(ct);
        var useKeyset = page.HasCursor || page.SafePage == 1;
        var isBackward = page.HasCursor && page.IsBackward;

        if (page.HasCursor)
        {
            var (ts, id) = KeysetCursorCodec.DecodeDateId(page.Cursor!);
            query = isBackward
                ? query.Where(p => p.CreatedAt > ts || (p.CreatedAt == ts && p.ProjectId > id))
                : query.Where(p => p.CreatedAt < ts || (p.CreatedAt == ts && p.ProjectId < id));
        }

        var ordered = isBackward
            ? query.OrderBy(p => p.CreatedAt).ThenBy(p => p.ProjectId)
            : query.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.ProjectId);

        var items = await (useKeyset ? ordered.Take(pageSize + 1) : ordered.Skip(page.Skip).Take(pageSize))
            .Select(p => new ProjectListItemDto(p.ProjectId, p.Title, p.Description, p.Status, p.MaxTeamSize,
                p.Members.Count(m => m.DeletedAt == null), p.CreatorId, p.Creator.FirstName + " " + p.Creator.LastName, p.CreatedAt, p.CoverImageUrl))
            .ToListAsync(ct);
        items = items
            .Select(i => i with { CoverImageUrl = i.CoverImageUrl ?? DefaultCoverCatalog.UrlFor($"project:{i.ProjectId}") })
            .ToList();

        if (useKeyset)
        {
            var (slice, next, prev, hasNext, hasPrev) = KeysetCursorCodec.FinalizeSlice(
                items, pageSize, page.HasCursor, isBackward, x => KeysetCursorCodec.EncodeDateId(x.CreatedAt, x.ProjectId));
            return new PagedResult<ProjectListItemDto>(slice, page.SafePage, pageSize, total, next, prev, hasNext, hasPrev);
        }

        var hasNextLegacy = page.Skip + items.Count < total;
        var hasPrevLegacy = page.SafePage > 1 && items.Count > 0;
        return new PagedResult<ProjectListItemDto>(
            items, page.SafePage, pageSize, total,
            hasNextLegacy && items.Count > 0 ? KeysetCursorCodec.EncodeDateId(items[^1].CreatedAt, items[^1].ProjectId) : null,
            hasPrevLegacy ? KeysetCursorCodec.EncodeDateId(items[0].CreatedAt, items[0].ProjectId) : null,
            hasNextLegacy, hasPrevLegacy);
    }

    public async Task<ProjectDetailDto> CreateProjectAsync(int studentId, CreateProjectRequest request, CancellationToken ct)
    {
        await EnsureStudentAsync(studentId, ct);
        var project = new Project { Title = request.Title.Trim(), Description = request.Description.Trim(), MaxTeamSize = request.MaxTeamSize, CreatorId = studentId, Status = ProjectStatus.Recruiting };
        project.Members.Add(new ProjectMember { StudentId = studentId, Role = "Team Lead" });
        db.Projects.Add(project);
        await db.SaveChangesAsync(ct);
        return await GetProjectAsync(project.ProjectId, ct);
    }

    public async Task<ProjectDetailDto> GetProjectAsync(int projectId, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().Include(p => p.Creator).Include(p => p.Members).ThenInclude(m => m.Student)
            .FirstOrDefaultAsync(p => p.ProjectId == projectId, ct) ?? throw new NotFoundException("Project not found.");
        var skills = await GetRequiredSkillsAsync(projectId, ct);
        var members = project.Members.Where(m => m.DeletedAt == null).Select(m => new ProjectMemberDto(m.StudentId, m.Student.FirstName, m.Student.LastName, m.Role, m.JoinedAt)).ToList();
        return new ProjectDetailDto(
            project.ProjectId,
            project.Title,
            project.Description,
            project.Status,
            project.MaxTeamSize,
            members.Count,
            project.CreatorId,
            project.Creator.FirstName + " " + project.Creator.LastName,
            project.CreatedAt,
            members,
            skills,
            project.CoverImageUrl ?? DefaultCoverCatalog.UrlFor($"project:{project.ProjectId}"));
    }

    public async Task<ProjectDetailDto> UpdateProjectAsync(int studentId, int projectId, UpdateProjectRequest request, CancellationToken ct)
    {
        if (request.Status.HasValue && !Enum.IsDefined(request.Status.Value))
            throw new BadRequestException("Invalid project status.");

        await db.ExecuteInTransactionAsync(IsolationLevel.Serializable, async token =>
        {
            var project = await LoadLockedProjectAsync(projectId, token);
            EnsureCreator(project, studentId);

            if (request.Title is not null) project.Title = request.Title.Trim();
            if (request.Description is not null) project.Description = request.Description.Trim();

            var now = _time.GetUtcNow().UtcDateTime;
            var previousStatus = project.Status;
            var targetStatus = request.Status ?? previousStatus;

            if (request.Status.HasValue)
                project.Status = targetStatus;

            // Leaving Recruiting auto-cancels all open invitations so students aren't left with dead pending rows.
            if (previousStatus == ProjectStatus.Recruiting && targetStatus != ProjectStatus.Recruiting)
            {
                var openInvites = await db.ProjectInvitations
                    .Where(i => i.ProjectId == projectId && i.Status == InvitationStatus.Pending)
                    .ToListAsync(token);
                foreach (var invite in openInvites)
                {
                    invite.Status = InvitationStatus.Cancelled;
                    invite.RespondedAt = now;
                }
            }

            if (request.MaxTeamSize.HasValue)
            {
                var currentSize = await db.ProjectMembers.CountAsync(m => m.ProjectId == projectId, token);
                if (request.MaxTeamSize.Value < currentSize)
                    throw new ConflictException("MaxTeamSize cannot be lower than the current team size.");

                if (targetStatus == ProjectStatus.Recruiting)
                {
                    var activePendingInvites = await db.ProjectInvitations.CountAsync(
                        i => i.ProjectId == projectId
                            && i.Status == InvitationStatus.Pending
                            && (i.ExpiresAt == null || i.ExpiresAt > now),
                        token);
                    if (request.MaxTeamSize.Value < currentSize + activePendingInvites)
                        throw new ConflictException($"MaxTeamSize cannot be lower than current members plus active pending invitations ({currentSize + activePendingInvites}). Cancel pending invitations first.");
                }

                project.MaxTeamSize = request.MaxTeamSize.Value;
            }

            if (project.Status == ProjectStatus.Completed && previousStatus != ProjectStatus.Completed)
            {
                var memberIds = await db.ProjectMembers.AsNoTracking()
                    .Where(m => m.ProjectId == projectId)
                    .Select(m => m.StudentId)
                    .ToListAsync(token);
                if (memberIds.Count > 0)
                    project.AddDomainEvent(new ProjectCompletedDomainEvent(project.ProjectId, project.Title, memberIds));
            }

            await db.SaveChangesAsync(token);
        }, ct);

        return await GetProjectAsync(projectId, ct);
    }

    public async Task DeleteProjectAsync(int studentId, int projectId, CancellationToken ct)
    {
        var project = await GetProjectEntityAsync(projectId, ct);
        EnsureCreator(project, studentId);
        await db.ExecuteInTransactionAsync(IsolationLevel.ReadCommitted, async token =>
        {
            var trackedProject = await LoadLockedProjectAsync(projectId, token);
            var now = _time.GetUtcNow().UtcDateTime;
            var tasks = await db.ProjectTasks.Where(t => t.ProjectId == projectId).ToListAsync(token);
            foreach (var task in tasks) task.DeletedAt = now;
            var invitations = await db.ProjectInvitations.Where(i => i.ProjectId == projectId).ToListAsync(token);
            foreach (var inv in invitations)
            {
                if (inv.Status == InvitationStatus.Pending)
                {
                    inv.Status = InvitationStatus.Cancelled;
                    inv.RespondedAt = now;
                }
                inv.DeletedAt = now;
            }
            trackedProject.DeletedAt = now;
            await db.SaveChangesAsync(token);
        }, ct);
    }

    #endregion

    #region Required Skills

    public async Task<IReadOnlyList<ProjectSkillDto>> GetRequiredSkillsAsync(int projectId, CancellationToken ct)
    {
        await EnsureProjectExistsAsync(projectId, ct);
        return await db.ProjectRequiredSkills.AsNoTracking().Where(x => x.ProjectId == projectId).Include(x => x.Skill)
            .OrderBy(x => x.Skill.Name).Select(x => new ProjectSkillDto(x.SkillId, x.Skill.Name, x.Skill.Category, x.RequiredLevel, x.IsMandatory, x.RequiredYearsOfExperience)).ToListAsync(ct);
    }

    public async Task UpsertRequiredSkillAsync(int studentId, int projectId, int skillId, UpsertRequiredSkillRequest request, CancellationToken ct)
    {
        var project = await GetProjectEntityAsync(projectId, ct); EnsureCreator(project, studentId);
        if (!Enum.IsDefined(request.RequiredLevel)) throw new BadRequestException("Invalid required proficiency level.");
        if (request.RequiredYearsOfExperience is < 0m or > 50m) throw new BadRequestException("Required years of experience must be between 0 and 50.");
        if (!await db.Skills.AnyAsync(s => s.SkillId == skillId, ct)) throw new NotFoundException("Skill not found.");
        var item = await db.ProjectRequiredSkills.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).FirstOrDefaultAsync(x => x.ProjectId == projectId && x.SkillId == skillId, ct);
        if (item is null) db.ProjectRequiredSkills.Add(new ProjectRequiredSkill { ProjectId = projectId, SkillId = skillId, RequiredLevel = request.RequiredLevel, IsMandatory = request.IsMandatory, RequiredYearsOfExperience = request.RequiredYearsOfExperience });
        else { item.DeletedAt = null; item.RequiredLevel = request.RequiredLevel; item.IsMandatory = request.IsMandatory; item.RequiredYearsOfExperience = request.RequiredYearsOfExperience; }
        await db.SaveChangesAsync(ct);
    }

    public async Task RemoveRequiredSkillAsync(int studentId, int projectId, int skillId, CancellationToken ct)
    {
        var project = await GetProjectEntityAsync(projectId, ct); EnsureCreator(project, studentId);
        var item = await db.ProjectRequiredSkills.FirstOrDefaultAsync(x => x.ProjectId == projectId && x.SkillId == skillId, ct)
            ?? throw new NotFoundException("Required skill not found.");
        item.DeletedAt = _time.GetUtcNow().UtcDateTime; await db.SaveChangesAsync(ct);
    }

    #endregion

    #region Team Members

    public async Task<IReadOnlyList<ProjectMemberDto>> GetMembersAsync(int projectId, CancellationToken ct)
    {
        await EnsureProjectExistsAsync(projectId, ct);
        return await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == projectId).Include(m => m.Student)
            .OrderBy(m => m.JoinedAt).Select(m => new ProjectMemberDto(m.StudentId, m.Student.FirstName, m.Student.LastName, m.Role, m.JoinedAt)).ToListAsync(ct);
    }

    public async Task UpdateMemberRoleAsync(int studentId, int projectId, int memberStudentId, UpdateProjectMemberRequest request, CancellationToken ct)
    {
        var project = await GetProjectEntityAsync(projectId, ct); EnsureCreator(project, studentId);
        var member = await db.ProjectMembers.FirstOrDefaultAsync(m => m.ProjectId == projectId && m.StudentId == memberStudentId, ct)
            ?? throw new NotFoundException("Project member not found.");
        member.Role = request.Role.Trim(); await db.SaveChangesAsync(ct);
    }

    public async Task RemoveMemberAsync(int studentId, int projectId, int memberStudentId, CancellationToken ct)
    {
        var project = await GetProjectEntityAsync(projectId, ct);
        if (studentId != project.CreatorId && studentId != memberStudentId) throw new ForbiddenException("Only the project creator or the member themselves can remove this member.");
        if (memberStudentId == project.CreatorId) throw new ConflictException("The project creator cannot leave or be removed from their own project.");
        await db.ExecuteInTransactionAsync(IsolationLevel.ReadCommitted, async token =>
        {
            var member = await db.ProjectMembers.FirstOrDefaultAsync(m => m.ProjectId == projectId && m.StudentId == memberStudentId, token)
                ?? throw new NotFoundException("Project member not found.");
            member.DeletedAt = _time.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(token);
            await db.ProjectTasks
                .Where(t => t.ProjectId == projectId && t.AssignedStudentId == memberStudentId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.AssignedStudentId, (int?)null), token);
        }, ct);
    }

    #endregion

    #region Recruitment Applications

    public async Task<IReadOnlyList<ProjectApplicationDto>> GetApplicationsAsync(int studentId, int projectId, CancellationToken ct)
    {
        var project = await GetProjectEntityAsync(projectId, ct); EnsureCreator(project, studentId);
        var applications = await db.ProjectApplications.AsNoTracking().Where(a => a.ProjectId == projectId).Include(a => a.Student)
            .OrderByDescending(a => a.AppliedAt).ToListAsync(ct);
        return applications.Select(ToApplicationDto).ToList();
    }

    public async Task<ProjectApplicationDto?> GetMyApplicationAsync(int studentId, int projectId, CancellationToken ct)
    {
        await GetProjectEntityAsync(projectId, ct);
        var application = await db.ProjectApplications.AsNoTracking().Include(a => a.Student)
            .Where(a => a.ProjectId == projectId && a.StudentId == studentId)
            .OrderByDescending(a => a.AppliedAt).FirstOrDefaultAsync(ct);
        return application is null ? null : ToApplicationDto(application);
    }

    public async Task<ProjectApplicationDto> ApplyAsync(int studentId, int projectId, CreateProjectApplicationRequest request, CancellationToken ct)
    {
        var project = await GetProjectEntityAsync(projectId, ct);
        await EnsureStudentAsync(studentId, ct);
        if (project.CreatorId == studentId || await db.ProjectMembers.AnyAsync(m => m.ProjectId == projectId && m.StudentId == studentId, ct))
            throw new ConflictException("You are already part of this project.");
        if (project.Status != ProjectStatus.Recruiting) throw new ConflictException("This project is not recruiting.");
        if (await db.ProjectApplications.AnyAsync(a => a.ProjectId == projectId && a.StudentId == studentId && a.Status == ApplicationStatus.Pending, ct))
            throw new ConflictException("You already have a pending application for this project.");
        var now = _time.GetUtcNow().UtcDateTime;
        if (await db.ProjectInvitations.AnyAsync(i =>
            i.ProjectId == projectId
            && i.StudentId == studentId
            && i.Status == InvitationStatus.Pending
            && (i.ExpiresAt == null || i.ExpiresAt > now), ct))
            throw new ConflictException("You already have a pending invitation to this project. Accept it from your Invitations inbox.");
        if (request.Message?.Length > 500) throw new BadRequestException("Application message cannot exceed 500 characters.");
        var application = new ProjectApplication { ProjectId = projectId, StudentId = studentId, Message = string.IsNullOrWhiteSpace(request.Message) ? null : request.Message.Trim() };
        db.ProjectApplications.Add(application); await db.SaveChangesAsync(ct);
        await db.Entry(application).Reference(a => a.Student).LoadAsync(ct);
        return ToApplicationDto(application);
    }

    public async Task<ProjectApplicationDto> ReviewApplicationAsync(int studentId, int projectId, int applicationId, ReviewProjectApplicationRequest request, CancellationToken ct)
    {
        if (request.Status is not (ApplicationStatus.Accepted or ApplicationStatus.Rejected))
            throw new BadRequestException("Application status must be Accepted or Rejected.");

        return await db.ExecuteInTransactionAsync(IsolationLevel.Serializable, async token =>
        {
            var project = await LoadLockedProjectAsync(projectId, token);
            EnsureCreator(project, studentId);

            var application = await db.ProjectApplications.Include(a => a.Student)
                .FirstOrDefaultAsync(a => a.ApplicationId == applicationId && a.ProjectId == projectId, token)
                ?? throw new NotFoundException("Application not found.");
            if (application.Status != ApplicationStatus.Pending)
                throw new ConflictException("Only pending applications can be reviewed.");

            if (request.Status == ApplicationStatus.Accepted)
            {
                if (project.Status != ProjectStatus.Recruiting)
                    throw new ConflictException("This project is not recruiting.");
                var now = _time.GetUtcNow().UtcDateTime;
                var memberCount = await db.ProjectMembers.CountAsync(m => m.ProjectId == projectId, token);
                if (memberCount >= project.MaxTeamSize)
                    throw new ConflictException("The project has reached its maximum team size.");

                var pendingInvites = await db.ProjectInvitations
                    .Where(i => i.ProjectId == projectId && i.Status == InvitationStatus.Pending)
                    .ToListAsync(token);
                var ownPendingInvite = pendingInvites.FirstOrDefault(i => i.StudentId == application.StudentId);
                var otherActivePendingCount = pendingInvites.Count(i =>
                    i.StudentId != application.StudentId && (i.ExpiresAt == null || i.ExpiresAt > now));

                if (memberCount + otherActivePendingCount >= project.MaxTeamSize)
                    throw new ConflictException("No available seats remain when accounting for current members and pending invitations. Cancel a pending invitation first.");

                var existingMembership = await db.ProjectMembers.IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                    .FirstOrDefaultAsync(m => m.ProjectId == projectId && m.StudentId == application.StudentId, token);
                if (existingMembership is not null && existingMembership.DeletedAt is null)
                    throw new ConflictException("Applicant is already a project member.");
                var memberRole = ownPendingInvite is not null && !string.IsNullOrWhiteSpace(ownPendingInvite.ProposedRole)
                    ? ownPendingInvite.ProposedRole.Trim()
                    : "Member";
                if (existingMembership is null)
                    db.ProjectMembers.Add(new ProjectMember { ProjectId = projectId, StudentId = application.StudentId, Role = memberRole, JoinedAt = now });
                else
                {
                    existingMembership.DeletedAt = null;
                    existingMembership.Role = memberRole;
                    existingMembership.JoinedAt = now;
                }

                if (ownPendingInvite is not null)
                {
                    ownPendingInvite.Status = InvitationStatus.Accepted;
                    ownPendingInvite.RespondedAt = now;
                }

                // If this acceptance fills the team, close any remaining pending (e.g. expired) invitation rows cleanly.
                if (memberCount + 1 >= project.MaxTeamSize)
                {
                    foreach (var remaining in pendingInvites.Where(i => i.Status == InvitationStatus.Pending))
                    {
                        remaining.Status = InvitationStatus.Cancelled;
                        remaining.RespondedAt = now;
                    }
                }
            }

            application.Status = request.Status;
            application.AddDomainEvent(new ApplicationReviewedDomainEvent(application.StudentId, project.Title, "Project", request.Status));
            await db.SaveChangesAsync(token);
            return ToApplicationDto(application);
        }, ct);
    }

    public async Task WithdrawApplicationAsync(int studentId, int projectId, int applicationId, CancellationToken ct)
    {
        var application = await db.ProjectApplications.FirstOrDefaultAsync(a => a.ApplicationId == applicationId && a.ProjectId == projectId, ct)
            ?? throw new NotFoundException("Application not found.");
        if (application.StudentId != studentId) throw new ForbiddenException("You can only withdraw your own application.");
        if (application.Status != ApplicationStatus.Pending) throw new ConflictException("Only pending applications can be withdrawn.");
        application.Status = ApplicationStatus.Withdrawn;
        application.DeletedAt = _time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    #endregion

    #region Sprint Tasks

    public async Task<IReadOnlyList<ProjectTaskDto>> GetProjectTasksAsync(int studentId, int projectId, CancellationToken ct)
    {
        await EnsureMemberAsync(studentId, projectId, ct);
        var tasks = await db.ProjectTasks.AsNoTracking().Where(t => t.ProjectId == projectId).Include(t => t.AssignedStudent)
            .OrderBy(t => t.DueDate).ThenBy(t => t.TaskId).ToListAsync(ct);
        return tasks.Select(ToTaskDto).ToList();
    }

    public async Task<ProjectTaskDto> CreateTaskAsync(int studentId, int projectId, CreateProjectTaskRequest request, CancellationToken ct)
    {
        await EnsureMemberAsync(studentId, projectId, ct);
        if (!Enum.IsDefined(request.Priority)) throw new BadRequestException("Invalid task priority.");
        var task = new ProjectTask { ProjectId = projectId, Title = request.Title.Trim(), Description = request.Description, DueDate = request.DueDate, Priority = request.Priority };
        db.ProjectTasks.Add(task); await db.SaveChangesAsync(ct); return ToTaskDto(task);
    }

    public async Task<ProjectTaskDto> GetTaskAsync(int studentId, int taskId, CancellationToken ct)
    {
        var task = await db.ProjectTasks.AsNoTracking().Include(t => t.AssignedStudent).FirstOrDefaultAsync(t => t.TaskId == taskId, ct)
            ?? throw new NotFoundException("Task not found.");
        await EnsureMemberAsync(studentId, task.ProjectId, ct); return ToTaskDto(task);
    }

    public async Task<ProjectTaskDto> UpdateTaskAsync(int studentId, int taskId, UpdateProjectTaskRequest request, CancellationToken ct)
    {
        var task = await db.ProjectTasks.Include(t => t.AssignedStudent).FirstOrDefaultAsync(t => t.TaskId == taskId, ct)
            ?? throw new NotFoundException("Task not found.");
        await EnsureMemberAsync(studentId, task.ProjectId, ct);
        var previousStatus = task.Status;
        if (request.Status.HasValue && request.Status.Value != previousStatus)
        {
            // Status drives XP: only the assignee or the project creator may move a task (unassigned tasks stay open to members).
            var creatorId = await db.Projects.Where(p => p.ProjectId == task.ProjectId).Select(p => p.CreatorId).FirstAsync(ct);
            var mayChangeStatus = studentId == creatorId || studentId == task.AssignedStudentId || task.AssignedStudentId is null;
            if (!mayChangeStatus)
                throw new ForbiddenException("Only the assignee or the project creator can change this task's status.");
        }
        if (request.Title is not null) task.Title = request.Title.Trim();
        if (request.Description is not null) task.Description = request.Description;
        if (request.Status.HasValue)
        {
            if (!Enum.IsDefined(request.Status.Value)) throw new BadRequestException("Invalid task status.");
            task.Status = request.Status.Value;
        }
        if (request.Priority.HasValue)
        {
            if (!Enum.IsDefined(request.Priority.Value)) throw new BadRequestException("Invalid task priority.");
            task.Priority = request.Priority.Value;
        }
        if (request.DueDate.HasValue) task.DueDate = request.DueDate.Value;
        if (task.Status == ProjectTaskStatus.Done && previousStatus != ProjectTaskStatus.Done && task.AssignedStudentId.HasValue)
        {
            task.AddDomainEvent(new TaskCompletedDomainEvent(task.TaskId, task.ProjectId, task.AssignedStudentId.Value, task.Title));
        }
        await db.SaveChangesAsync(ct); return ToTaskDto(task);
    }

    public async Task AssignTaskAsync(int studentId, int taskId, AssignTaskRequest request, CancellationToken ct)
    {
        var task = await db.ProjectTasks.FirstOrDefaultAsync(t => t.TaskId == taskId, ct) ?? throw new NotFoundException("Task not found.");
        var project = await GetProjectEntityAsync(task.ProjectId, ct); EnsureCreator(project, studentId);
        if (!await db.ProjectMembers.AnyAsync(m => m.ProjectId == task.ProjectId && m.StudentId == request.StudentId, ct))
            throw new BadRequestException("Task can only be assigned to a confirmed project member.");
        task.AssignedStudentId = request.StudentId;
        task.AddDomainEvent(new TaskAssignedDomainEvent(task.TaskId, task.ProjectId, request.StudentId, task.Title));
        await db.SaveChangesAsync(ct);
    }

    public async Task UnassignTaskAsync(int studentId, int taskId, CancellationToken ct)
    {
        var task = await db.ProjectTasks.FirstOrDefaultAsync(t => t.TaskId == taskId, ct) ?? throw new NotFoundException("Task not found.");
        var project = await GetProjectEntityAsync(task.ProjectId, ct); EnsureCreator(project, studentId);
        task.AssignedStudentId = null; await db.SaveChangesAsync(ct);
    }

    public async Task DeleteTaskAsync(int studentId, int taskId, CancellationToken ct)
    {
        var task = await db.ProjectTasks.FirstOrDefaultAsync(t => t.TaskId == taskId, ct) ?? throw new NotFoundException("Task not found.");
        var project = await GetProjectEntityAsync(task.ProjectId, ct); EnsureCreator(project, studentId);
        task.DeletedAt = _time.GetUtcNow().UtcDateTime; await db.SaveChangesAsync(ct);
    }

    #endregion

    #region Helpers & Mapping

    private async Task<Project> LoadLockedProjectAsync(int projectId, CancellationToken ct)
    {
        var project = db.Database.ProviderName?.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) == true
            ? await db.Projects
                .FromSql($"SELECT * FROM [Project] WITH (UPDLOCK, ROWLOCK) WHERE [ProjectId] = {projectId} AND [DeletedAt] IS NULL")
                .FirstOrDefaultAsync(ct)
            : await db.Projects.FirstOrDefaultAsync(p => p.ProjectId == projectId, ct);

        return project ?? throw new NotFoundException("Project not found.");
    }

    private async Task<Project> GetProjectEntityAsync(int id, CancellationToken ct) => await db.Projects.FirstOrDefaultAsync(p => p.ProjectId == id, ct) ?? throw new NotFoundException("Project not found.");
    private async Task EnsureProjectExistsAsync(int id, CancellationToken ct) { if (!await db.Projects.AnyAsync(p => p.ProjectId == id, ct)) throw new NotFoundException("Project not found."); }
    private async Task EnsureStudentAsync(int id, CancellationToken ct) { if (!await db.Students.AnyAsync(s => s.StudentId == id, ct)) throw new NotFoundException("Student not found."); }
    private async Task EnsureMemberAsync(int studentId, int projectId, CancellationToken ct)
    {
        await EnsureProjectExistsAsync(projectId, ct);
        if (!await db.ProjectMembers.AnyAsync(m => m.ProjectId == projectId && m.StudentId == studentId, ct)) throw new ForbiddenException("You must be a confirmed project member to access its tasks.");
    }
    private static void EnsureCreator(Project project, int studentId) { if (project.CreatorId != studentId) throw new ForbiddenException("Only the project creator can perform this action."); }
    private static ProjectApplicationDto ToApplicationDto(ProjectApplication a) => new(a.ApplicationId, a.ProjectId, a.StudentId, a.Student.FirstName + " " + a.Student.LastName, a.Message, a.Status, a.AppliedAt);
    private static ProjectTaskDto ToTaskDto(ProjectTask t) => new(t.TaskId, t.Title, t.Description, t.Status, t.Priority, t.DueDate, t.ProjectId, t.AssignedStudentId, t.AssignedStudent is null ? null : t.AssignedStudent.FirstName + " " + t.AssignedStudent.LastName);

    #endregion
}
