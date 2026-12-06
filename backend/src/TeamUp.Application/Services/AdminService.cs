// Date: 2026-11-21
// Purpose: Platform admin service with guarded role escalation, immediate SecurityStamp revocation, universal restore, and immutable audit logs (STRIDE THR-R-01, THR-E-02, THR-E-03).

using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;
using TeamUp.Application.Admin;
using TeamUp.Application.Auth;
using TeamUp.Application.Common;
using TeamUp.Application.Common.Caching;
using TeamUp.Application.Common.Exceptions;
using TeamUp.Application.Common.Interfaces;
using TeamUp.Application.Common.Security;
using TeamUp.Application.Projects;
using TeamUp.Domain.Common;
using TeamUp.Domain.Enums;
using TeamUp.Domain.Events;

namespace TeamUp.Application.Services;

public sealed class AdminService(
    IAppDbContext db,
    IOptions<AdminOptions> adminOptions,
    ISecurityStampValidator stampValidator,
    IAuditLogService auditLog,
    HybridCache cache,
    TimeProvider? timeProvider = null) : IAdminService
{
    private DateTime UtcNow => (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    #region Dashboard & Role Governance

    private static async Task<(int Active, int Deleted)> CountByActiveStateAsync<T>(
        IQueryable<T> set,
        Expression<Func<T, bool>> isActiveExpr,
        CancellationToken ct) where T : class
    {
        var buckets = await set.AsNoTracking()
            .IgnoreQueryFilters([QueryFilterNames.SoftDelete])
            .GroupBy(isActiveExpr)
            .Select(g => new { IsActive = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var active = 0;
        var deleted = 0;
        foreach (var b in buckets)
        {
            if (b.IsActive) active += b.Count;
            else deleted += b.Count;
        }
        return (active, deleted);
    }

    public async Task<AdminDashboardDto> GetDashboardStatsAsync(CancellationToken ct = default)
    {
        var now = UtcNow;

        var (activeStudents, deletedStudents) = await CountByActiveStateAsync(db.Students, s => s.DeletedAt == null, ct);
        var unverifiedStudents = await db.Students.AsNoTracking().CountAsync(s => s.EmailVerifiedAtUtc == null, ct);
        var (activeUnis, deletedUnis) = await CountByActiveStateAsync(db.Universities, u => u.DeletedAt == null, ct);
        var (activeFaculties, deletedFaculties) = await CountByActiveStateAsync(db.Faculties, f => f.DeletedAt == null, ct);
        var (activeSkills, deletedSkills) = await CountByActiveStateAsync(db.Skills, s => s.DeletedAt == null, ct);
        var (activeProjects, deletedProjects) = await CountByActiveStateAsync(db.Projects, p => p.DeletedAt == null, ct);
        var recruitingProjects = await db.Projects.AsNoTracking().CountAsync(p => p.Status == ProjectStatus.Recruiting, ct);
        var (activeOrgs, deletedOrgs) = await CountByActiveStateAsync(db.Organizations, o => o.DeletedAt == null, ct);
        var (activeEvents, deletedEvents) = await CountByActiveStateAsync(db.Events, e => e.DeletedAt == null, ct);
        var (activeBadges, deletedBadges) = await CountByActiveStateAsync(db.Badges, b => b.DeletedAt == null, ct);

        var pendingOrgRequests = await db.OrganizationCreationRequests.AsNoTracking()
            .CountAsync(r => r.Status == ApplicationStatus.Pending, ct);
        var totalAuditLogs = await db.AuditLogs.AsNoTracking().CountAsync(ct);
        var pendingProjectApps = await db.ProjectApplications.AsNoTracking()
            .CountAsync(a => a.Status == ApplicationStatus.Pending, ct);

        var pendingInvites = await db.ProjectInvitations.AsNoTracking()
            .CountAsync(i => i.Status == InvitationStatus.Pending && (i.ExpiresAt == null || i.ExpiresAt > now), ct);
        var invBuckets = await db.ProjectInvitations.AsNoTracking()
            .Where(i => i.Status == InvitationStatus.Accepted || i.Status == InvitationStatus.Rejected)
            .GroupBy(i => i.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var acceptedInvites = invBuckets.FirstOrDefault(x => x.Status == InvitationStatus.Accepted)?.Count ?? 0;
        var rejectedInvites = invBuckets.FirstOrDefault(x => x.Status == InvitationStatus.Rejected)?.Count ?? 0;
        var decidedInvites = acceptedInvites + rejectedInvites;
        var acceptanceRate = decidedInvites > 0
            ? Math.Round(acceptedInvites * 100.0 / decidedInvites, 1)
            : 0d;

        var roles = await db.Students.AsNoTracking()
            .GroupBy(s => s.Role)
            .Select(g => new { Role = g.Key.ToString(), Count = g.Count() })
            .ToDictionaryAsync(x => x.Role, x => x.Count, ct);

        return new AdminDashboardDto(
            activeStudents,
            activeUnis,
            activeFaculties,
            deletedStudents,
            deletedUnis,
            deletedFaculties,
            roles,
            pendingOrgRequests,
            deletedSkills,
            deletedProjects,
            deletedOrgs,
            deletedEvents,
            deletedBadges,
            activeProjects,
            recruitingProjects,
            activeSkills,
            activeOrgs,
            activeEvents,
            activeBadges,
            totalAuditLogs,
            unverifiedStudents,
            pendingProjectApps,
            pendingInvites,
            acceptedInvites,
            acceptanceRate);
    }

    public async Task<StudentSummaryDto> UpdateStudentRoleAsync(
        int studentId, UserRole newRole, int actorStudentId = 0, CancellationToken ct = default)
    {
        var student = await db.Students
            .Include(s => s.Faculty!)
            .ThenInclude(f => f.University)
            .Include(s => s.Profile)
            .FirstOrDefaultAsync(s => s.StudentId == studentId, ct)
            ?? throw new NotFoundException($"Student with ID {studentId} was not found.");

        var oldRole = student.Role;

        // STRIDE THR-E-03: protect PlatformAdmin elevation from single-admin runtime escalation
        if (newRole == UserRole.PlatformAdmin && oldRole != UserRole.PlatformAdmin
            && !adminOptions.Value.AllowRuntimePlatformAdminPromotion)
        {
            throw new ForbiddenException(
                "Runtime elevation to PlatformAdmin is restricted. Provision PlatformAdmin accounts via bootstrap configuration or database seeders.");
        }

        if (actorStudentId > 0 && actorStudentId == studentId
            && oldRole == UserRole.PlatformAdmin && newRole != UserRole.PlatformAdmin)
        {
            throw new ConflictException("Administrators cannot demote their own PlatformAdmin account.");
        }

        if (oldRole == UserRole.PlatformAdmin && newRole != UserRole.PlatformAdmin)
        {
            var platformAdminCount = await db.Students.CountAsync(s => s.Role == UserRole.PlatformAdmin, ct);
            if (platformAdminCount <= 1)
                throw new ConflictException("Cannot demote the last active PlatformAdmin account.");
        }

        student.Role = newRole;
        // STRIDE THR-E-02: immediately invalidate existing access and refresh tokens on role modification
        student.SecurityStamp = Guid.NewGuid();
        student.RefreshToken = null;
        student.RefreshTokenExpiresAt = null;
        await db.SaveChangesAsync(ct);

        stampValidator.Invalidate(studentId);

        await auditLog.RecordAsync(
            "RoleChanged",
            "Student",
            studentId.ToString(),
            oldValues: new { Role = oldRole.ToString() },
            newValues: new { Role = newRole.ToString() },
            actorStudentIdOverride: actorStudentId > 0 ? actorStudentId : null,
            ct: ct);

        return new StudentSummaryDto(
            student.StudentId,
            student.FirstName,
            student.LastName,
            student.Email,
            student.AcademicYear,
            student.Role.ToString(),
            student.FacultyId,
            AffiliationFormatting.GetFacultyDisplay(student),
            AffiliationFormatting.GetUniversityDisplay(student),
            student.Profile?.PhotoUrl,
            student.ShowEmailInDirectory,
            student.EmailNotificationsEnabled,
            student.ReceiveLeaderboardDigests,
            student.ReceiveProjectMatchEmails,
            student.AffiliationType,
            student.City,
            student.IsEmailVerified);
    }

    #endregion

    #region Recycle Bin & Restore

    // Admin restore previews show only the most recent deletions per type; unbounded listings
    // grow forever in a long-lived database. The cap is configurable via Admin:SoftDeletedPreviewLimit.
    private int SoftDeletedPreviewLimit => Math.Max(adminOptions.Value.SoftDeletedPreviewLimit, 1);

    public async Task<IReadOnlyList<SoftDeletedItemDto>> GetSoftDeletedRecordsAsync(string? entityType, CancellationToken ct = default)
    {
        var list = new List<SoftDeletedItemDto>();
        var type = entityType?.Trim().ToLowerInvariant();

        if (string.IsNullOrEmpty(type) || type is "student" or "students")
        {
            list.AddRange(await db.Students.AsNoTracking().IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                .Where(s => s.DeletedAt != null)
                .OrderByDescending(s => s.DeletedAt).Take(SoftDeletedPreviewLimit)
                .Select(s => new SoftDeletedItemDto(s.StudentId, "Student", $"{s.FirstName} {s.LastName} ({s.Email})", s.DeletedAt!.Value))
                .ToListAsync(ct));
        }

        if (string.IsNullOrEmpty(type) || type is "university" or "universities")
        {
            list.AddRange(await db.Universities.AsNoTracking().IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                .Where(u => u.DeletedAt != null)
                .OrderByDescending(u => u.DeletedAt).Take(SoftDeletedPreviewLimit)
                .Select(u => new SoftDeletedItemDto(u.UniversityId, "University", u.Name, u.DeletedAt!.Value))
                .ToListAsync(ct));
        }

        if (string.IsNullOrEmpty(type) || type is "faculty" or "faculties")
        {
            list.AddRange(await db.Faculties.AsNoTracking().IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                .Where(f => f.DeletedAt != null)
                .OrderByDescending(f => f.DeletedAt).Take(SoftDeletedPreviewLimit)
                .Select(f => new SoftDeletedItemDto(f.FacultyId, "Faculty", $"{f.Name} ({f.Code})", f.DeletedAt!.Value))
                .ToListAsync(ct));
        }

        if (string.IsNullOrEmpty(type) || type is "skill" or "skills")
        {
            list.AddRange(await db.Skills.AsNoTracking().IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                .Where(s => s.DeletedAt != null)
                .OrderByDescending(s => s.DeletedAt).Take(SoftDeletedPreviewLimit)
                .Select(s => new SoftDeletedItemDto(s.SkillId, "Skill", $"{s.Name} ({s.Category})", s.DeletedAt!.Value))
                .ToListAsync(ct));
        }

        if (string.IsNullOrEmpty(type) || type is "project" or "projects")
        {
            list.AddRange(await db.Projects.AsNoTracking().IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                .Where(p => p.DeletedAt != null)
                .OrderByDescending(p => p.DeletedAt).Take(SoftDeletedPreviewLimit)
                .Select(p => new SoftDeletedItemDto(p.ProjectId, "Project", p.Title, p.DeletedAt!.Value))
                .ToListAsync(ct));
        }

        if (string.IsNullOrEmpty(type) || type is "organization" or "organizations")
        {
            list.AddRange(await db.Organizations.AsNoTracking().IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                .Where(o => o.DeletedAt != null)
                .OrderByDescending(o => o.DeletedAt).Take(SoftDeletedPreviewLimit)
                .Select(o => new SoftDeletedItemDto(o.OrganizationId, "Organization", o.Name, o.DeletedAt!.Value))
                .ToListAsync(ct));
        }

        if (string.IsNullOrEmpty(type) || type is "event" or "events")
        {
            list.AddRange(await db.Events.AsNoTracking().IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                .Where(e => e.DeletedAt != null)
                .OrderByDescending(e => e.DeletedAt).Take(SoftDeletedPreviewLimit)
                .Select(e => new SoftDeletedItemDto(e.EventId, "Event", e.Title, e.DeletedAt!.Value))
                .ToListAsync(ct));
        }

        if (string.IsNullOrEmpty(type) || type is "badge" or "badges")
        {
            list.AddRange(await db.Badges.AsNoTracking().IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                .Where(b => b.DeletedAt != null)
                .OrderByDescending(b => b.DeletedAt).Take(SoftDeletedPreviewLimit)
                .Select(b => new SoftDeletedItemDto(b.BadgeId, "Badge", b.Name, b.DeletedAt!.Value))
                .ToListAsync(ct));
        }

        return list.OrderByDescending(x => x.DeletedAt).ToList();
    }

    public async Task RestoreEntityAsync(string entityType, int id, CancellationToken ct = default)
    {
        var type = entityType.Trim().ToLowerInvariant();
        string canonicalType;
        DateTime? previousDeletedAt;

        switch (type)
        {
            case "student" or "students":
                var student = await db.Students.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).FirstOrDefaultAsync(s => s.StudentId == id, ct)
                    ?? throw new NotFoundException($"Student with ID {id} was not found.");
                canonicalType = "Student";
                previousDeletedAt = student.DeletedAt;
                if (student.DeletedAt is not null)
                {
                    student.DeletedAt = null;
                    student.SecurityStamp = Guid.NewGuid();
                    await db.SaveChangesAsync(ct);
                    stampValidator.Invalidate(id);
                }
                break;

            case "university" or "universities":
                var uni = await db.Universities.IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                    .Include(u => u.Faculties)
                    .FirstOrDefaultAsync(u => u.UniversityId == id, ct)
                    ?? throw new NotFoundException($"University with ID {id} was not found.");
                canonicalType = "University";
                previousDeletedAt = uni.DeletedAt;
                if (uni.DeletedAt is not null)
                {
                    uni.DeletedAt = null;
                    foreach (var f in uni.Faculties)
                        f.DeletedAt = null;
                    await db.SaveChangesAsync(ct);
                    await cache.RemoveAsync(CatalogCacheKeys.AcademicCatalog, ct);
                }
                break;

            case "faculty" or "faculties":
                var faculty = await db.Faculties.IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                    .Include(f => f.University)
                    .FirstOrDefaultAsync(f => f.FacultyId == id, ct)
                    ?? throw new NotFoundException($"Faculty with ID {id} was not found.");

                if (faculty.University.DeletedAt is not null)
                    throw new ConflictException(
                        $"Cannot restore faculty '{faculty.Name}' because its parent university '{faculty.University.Name}' is soft-deleted. Restore the university first.");

                canonicalType = "Faculty";
                previousDeletedAt = faculty.DeletedAt;
                if (faculty.DeletedAt is not null)
                {
                    faculty.DeletedAt = null;
                    await db.SaveChangesAsync(ct);
                    await cache.RemoveAsync(CatalogCacheKeys.AcademicCatalog, ct);
                }
                break;

            case "skill" or "skills":
                var skill = await db.Skills.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).FirstOrDefaultAsync(s => s.SkillId == id, ct)
                    ?? throw new NotFoundException($"Skill with ID {id} was not found.");
                canonicalType = "Skill";
                previousDeletedAt = skill.DeletedAt;
                if (skill.DeletedAt is not null)
                {
                    skill.DeletedAt = null;
                    await db.SaveChangesAsync(ct);
                    await cache.RemoveAsync(CatalogCacheKeys.MasterSkills, ct);
                }
                break;

            case "project" or "projects":
                var project = await db.Projects.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).FirstOrDefaultAsync(p => p.ProjectId == id, ct)
                    ?? throw new NotFoundException($"Project with ID {id} was not found.");
                canonicalType = "Project";
                previousDeletedAt = project.DeletedAt;
                if (project.DeletedAt is not null)
                {
                    project.DeletedAt = null;
                    await db.SaveChangesAsync(ct);
                }
                break;

            case "organization" or "organizations":
                var org = await db.Organizations.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).FirstOrDefaultAsync(o => o.OrganizationId == id, ct)
                    ?? throw new NotFoundException($"Organization with ID {id} was not found.");
                canonicalType = "Organization";
                previousDeletedAt = org.DeletedAt;
                if (org.DeletedAt is not null)
                {
                    org.DeletedAt = null;
                    await db.SaveChangesAsync(ct);
                }
                break;

            case "event" or "events":
                var evt = await db.Events.IgnoreQueryFilters([QueryFilterNames.SoftDelete])
                    .Include(e => e.Organization)
                    .Include(e => e.Sessions)
                    .FirstOrDefaultAsync(e => e.EventId == id, ct)
                    ?? throw new NotFoundException($"Event with ID {id} was not found.");
                if (evt.Organization.DeletedAt is not null)
                    throw new ConflictException(
                        $"Cannot restore event '{evt.Title}' because its parent organization '{evt.Organization.Name}' is soft-deleted. Restore the organization first.");
                canonicalType = "Event";
                previousDeletedAt = evt.DeletedAt;
                if (evt.DeletedAt is not null)
                {
                    evt.DeletedAt = null;
                    foreach (var s in evt.Sessions)
                        s.DeletedAt = null;
                    await db.SaveChangesAsync(ct);
                }
                break;

            case "badge" or "badges":
                var badge = await db.Badges.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).FirstOrDefaultAsync(b => b.BadgeId == id, ct)
                    ?? throw new NotFoundException($"Badge with ID {id} was not found.");
                canonicalType = "Badge";
                previousDeletedAt = badge.DeletedAt;
                if (badge.DeletedAt is not null)
                {
                    badge.DeletedAt = null;
                    await db.SaveChangesAsync(ct);
                    await cache.RemoveAsync(CatalogCacheKeys.BadgeCatalog, ct);
                }
                break;

            default:
                throw new BadRequestException(
                    $"Unsupported entity type '{entityType}'. Supported types: student, university, faculty, skill, project, organization, event, badge.");
        }

        if (previousDeletedAt is not null)
        {
            await auditLog.RecordAsync(
                "EntityRestored",
                canonicalType,
                id.ToString(),
                oldValues: new { DeletedAt = previousDeletedAt },
                newValues: new { DeletedAt = (DateTime?)null },
                ct: ct);
        }
    }

    #endregion

    #region Audit Logs

    private IQueryable<Domain.Entities.AuditLog> BuildAuditLogQuery(
        string? action,
        string? entityType,
        int? actorStudentId,
        DateTime? from,
        DateTime? to,
        string? entityId,
        string? search)
    {
        var query = db.AuditLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(action))
        {
            var act = action.Trim();
            query = query.Where(a => a.Action == act);
        }

        if (!string.IsNullOrWhiteSpace(entityType))
        {
            var type = entityType.Trim();
            query = query.Where(a => a.EntityType == type);
        }

        if (actorStudentId.HasValue)
            query = query.Where(a => a.ActorStudentId == actorStudentId.Value);

        if (from.HasValue)
            query = query.Where(a => a.OccurredAt >= from.Value);

        if (to.HasValue)
            query = query.Where(a => a.OccurredAt <= to.Value);

        if (!string.IsNullOrWhiteSpace(entityId))
        {
            var idText = entityId.Trim();
            query = query.Where(a => a.EntityId == idText);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(a =>
                a.Action.Contains(term)
                || a.EntityType.Contains(term)
                || a.EntityId.Contains(term)
                || (a.ActorEmail != null && a.ActorEmail.Contains(term))
                || (a.NewValues != null && a.NewValues.Contains(term))
                || (a.OldValues != null && a.OldValues.Contains(term)));
        }

        return query;
    }

    public async Task<PagedResult<AuditLogDto>> GetAuditLogsAsync(
        string? action,
        string? entityType,
        int? actorStudentId,
        PageRequest page,
        DateTime? from = null,
        DateTime? to = null,
        string? entityId = null,
        string? search = null,
        CancellationToken ct = default)
    {
        var query = BuildAuditLogQuery(action, entityType, actorStudentId, from, to, entityId, search);
        var pageSize = page.SafePageSize;
        var total = await query.CountAsync(ct);

        if (page.HasCursor || page.SafePage == 1)
        {
            var isBackward = page.HasCursor && page.IsBackward;
            if (page.HasCursor)
            {
                var (ts, id) = KeysetCursorCodec.DecodeDateId(page.Cursor!);
                query = isBackward
                    ? query.Where(a => a.OccurredAt > ts || (a.OccurredAt == ts && a.AuditLogId > id))
                    : query.Where(a => a.OccurredAt < ts || (a.OccurredAt == ts && a.AuditLogId < id));
            }

            var ordered = isBackward
                ? query.OrderBy(a => a.OccurredAt).ThenBy(a => a.AuditLogId)
                : query.OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.AuditLogId);

            var raw = await ordered
                .Take(pageSize + 1)
                .Select(a => new AuditLogDto(
                    a.AuditLogId,
                    a.ActorStudentId,
                    a.ActorEmail,
                    a.Action,
                    a.EntityType,
                    a.EntityId,
                    a.OldValues,
                    a.NewValues,
                    a.ClientIp,
                    a.OccurredAt))
                .ToListAsync(ct);

            var (slice, next, prev, hasNext, hasPrev) = KeysetCursorCodec.FinalizeSlice(
                raw, pageSize, page.HasCursor, isBackward, x => KeysetCursorCodec.EncodeDateId(x.OccurredAt, x.AuditLogId));
            return new PagedResult<AuditLogDto>(slice, page.SafePage, pageSize, total, next, prev, hasNext, hasPrev);
        }

        var items = await query
            .OrderByDescending(a => a.OccurredAt)
            .ThenByDescending(a => a.AuditLogId)
            .Skip(page.Skip)
            .Take(pageSize)
            .Select(a => new AuditLogDto(
                a.AuditLogId,
                a.ActorStudentId,
                a.ActorEmail,
                a.Action,
                a.EntityType,
                a.EntityId,
                a.OldValues,
                a.NewValues,
                a.ClientIp,
                a.OccurredAt))
            .ToListAsync(ct);

        var legacyHasNext = page.Skip + items.Count < total;
        var legacyHasPrev = page.SafePage > 1 && items.Count > 0;
        return new PagedResult<AuditLogDto>(
            items, page.SafePage, pageSize, total,
            legacyHasNext && items.Count > 0 ? KeysetCursorCodec.EncodeDateId(items[^1].OccurredAt, items[^1].AuditLogId) : null,
            legacyHasPrev ? KeysetCursorCodec.EncodeDateId(items[0].OccurredAt, items[0].AuditLogId) : null,
            legacyHasNext, legacyHasPrev);
    }

    public async Task<AuditLogFacetsDto> GetAuditLogFacetsAsync(CancellationToken ct = default)
    {
        var actions = await db.AuditLogs.AsNoTracking()
            .Select(a => a.Action)
            .Distinct()
            .OrderBy(a => a)
            .Take(200)
            .ToListAsync(ct);

        var entityTypes = await db.AuditLogs.AsNoTracking()
            .Select(a => a.EntityType)
            .Distinct()
            .OrderBy(e => e)
            .Take(100)
            .ToListAsync(ct);

        return new AuditLogFacetsDto(actions, entityTypes);
    }

    public async IAsyncEnumerable<string> StreamAuditLogsCsvAsync(
        string? action,
        string? entityType,
        int? actorStudentId,
        DateTime? from = null,
        DateTime? to = null,
        string? entityId = null,
        string? search = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        const int MaxExportRows = 10_000;
        yield return CsvExportHelper.FormatRow([
            "AuditLogId", "OccurredAtUtc", "Action", "EntityType", "EntityId",
            "ActorStudentId", "ActorEmail", "ClientIp", "OldValues", "NewValues"
        ]);

        var rows = BuildAuditLogQuery(action, entityType, actorStudentId, from, to, entityId, search)
            .OrderByDescending(a => a.OccurredAt)
            .ThenByDescending(a => a.AuditLogId)
            .Take(MaxExportRows)
            .Select(a => new
            {
                a.AuditLogId,
                a.OccurredAt,
                a.Action,
                a.EntityType,
                a.EntityId,
                a.ActorStudentId,
                a.ActorEmail,
                a.ClientIp,
                a.OldValues,
                a.NewValues
            })
            .AsAsyncEnumerable()
            .WithCancellation(ct);

        await foreach (var r in rows)
        {
            yield return CsvExportHelper.FormatRow([
                r.AuditLogId.ToString(),
                DateTime.SpecifyKind(r.OccurredAt, DateTimeKind.Utc).ToString("O"),
                r.Action,
                r.EntityType,
                r.EntityId,
                r.ActorStudentId?.ToString(),
                r.ActorEmail,
                r.ClientIp,
                r.OldValues,
                r.NewValues
            ]);
        }
    }

    #endregion

    #region Project Invitations Moderation

    public async Task<PagedResult<ProjectInvitationDto>> GetAdminInvitationsAsync(
        InvitationStatus? status,
        int? projectId,
        int? studentId,
        string? search,
        PageRequest page,
        CancellationToken ct = default)
    {
        var now = UtcNow;
        var query = db.ProjectInvitations.AsNoTracking().AsQueryable();

        if (status.HasValue)
            query = query.Where(i => i.Status == status.Value);

        if (projectId.HasValue)
            query = query.Where(i => i.ProjectId == projectId.Value);

        if (studentId.HasValue)
            query = query.Where(i => i.StudentId == studentId.Value);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(i =>
                i.Project.Title.Contains(term)
                || i.Student.FirstName.Contains(term)
                || i.Student.LastName.Contains(term)
                || i.Sender.FirstName.Contains(term)
                || i.Sender.LastName.Contains(term)
                || i.ProposedRole.Contains(term));
        }

        var pageSize = page.SafePageSize;
        var total = await query.CountAsync(ct);
        var useKeyset = page.HasCursor || page.SafePage == 1;
        var isBackward = page.HasCursor && page.IsBackward;

        if (page.HasCursor)
        {
            var (ts, id) = KeysetCursorCodec.DecodeDateId(page.Cursor!);
            query = isBackward
                ? query.Where(i => i.CreatedAt > ts || (i.CreatedAt == ts && i.InvitationId > id))
                : query.Where(i => i.CreatedAt < ts || (i.CreatedAt == ts && i.InvitationId < id));
        }

        var ordered = isBackward
            ? query.OrderBy(i => i.CreatedAt).ThenBy(i => i.InvitationId)
            : query.OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.InvitationId);

        var pagedQuery = useKeyset
            ? ordered.Take(pageSize + 1)
            : ordered.Skip(page.Skip).Take(pageSize);

        var rows = await pagedQuery
            .Select(i => new
            {
                i.InvitationId,
                i.ProjectId,
                ProjectTitle = i.Project.Title,
                ProjectDescription = i.Project.Description,
                ProjectStatus = i.Project.Status,
                CurrentMemberCount = i.Project.Members.Count,
                i.Project.MaxTeamSize,
                i.Project.CoverImageUrl,
                i.StudentId,
                StudentFirst = i.Student.FirstName,
                StudentLast = i.Student.LastName,
                StudentPhotoUrl = i.Student.Profile != null ? i.Student.Profile.PhotoUrl : null,
                StudentFacultyName = i.Student.Faculty != null ? i.Student.Faculty.Name : null,
                StudentUniversityName = i.Student.Faculty != null ? i.Student.Faculty.University.Name : null,
                i.SenderId,
                SenderFirst = i.Sender.FirstName,
                SenderLast = i.Sender.LastName,
                SenderPhotoUrl = i.Sender.Profile != null ? i.Sender.Profile.PhotoUrl : null,
                i.Message,
                i.Status,
                i.CreatedAt,
                i.RespondedAt,
                i.ProposedRole,
                i.ExpiresAt,
            })
            .ToListAsync(ct);

        var mapped = rows.Select(r => new ProjectInvitationDto(
            r.InvitationId,
            r.ProjectId,
            r.ProjectTitle,
            r.ProjectDescription,
            r.ProjectStatus,
            r.CurrentMemberCount,
            r.MaxTeamSize,
            r.StudentId,
            $"{r.StudentFirst} {r.StudentLast}",
            r.SenderId,
            $"{r.SenderFirst} {r.SenderLast}",
            r.Message,
            r.Status,
            r.CreatedAt,
            r.RespondedAt,
            r.ProposedRole,
            r.ExpiresAt,
            r.StudentPhotoUrl,
            r.SenderPhotoUrl,
            r.CoverImageUrl,
            r.StudentFacultyName,
            r.StudentUniversityName,
            r.Status == InvitationStatus.Pending && r.ExpiresAt.HasValue && r.ExpiresAt.Value <= now
        )).ToList();

        if (useKeyset)
        {
            var (slice, next, prev, hasNext, hasPrev) = KeysetCursorCodec.FinalizeSlice(
                mapped, pageSize, page.HasCursor, isBackward, x => KeysetCursorCodec.EncodeDateId(x.CreatedAt, x.InvitationId));
            return new PagedResult<ProjectInvitationDto>(slice, page.SafePage, pageSize, total, next, prev, hasNext, hasPrev);
        }

        var invHasNext = page.Skip + mapped.Count < total;
        var invHasPrev = page.SafePage > 1 && mapped.Count > 0;
        return new PagedResult<ProjectInvitationDto>(
            mapped, page.SafePage, pageSize, total,
            invHasNext && mapped.Count > 0 ? KeysetCursorCodec.EncodeDateId(mapped[^1].CreatedAt, mapped[^1].InvitationId) : null,
            invHasPrev ? KeysetCursorCodec.EncodeDateId(mapped[0].CreatedAt, mapped[0].InvitationId) : null,
            invHasNext, invHasPrev);
    }

    public async Task<ProjectInvitationDto> AdminCancelInvitationAsync(
        int invitationId,
        int actorStudentId,
        string? reason = null,
        CancellationToken ct = default)
    {
        var invitation = await db.ProjectInvitations
            .Include(i => i.Project).ThenInclude(p => p.Members)
            .Include(i => i.Student).ThenInclude(s => s.Profile)
            .Include(i => i.Student).ThenInclude(s => s.Faculty!).ThenInclude(f => f.University)
            .Include(i => i.Sender).ThenInclude(s => s.Profile)
            .FirstOrDefaultAsync(i => i.InvitationId == invitationId, ct)
            ?? throw new NotFoundException($"Project invitation with ID {invitationId} was not found.");

        if (invitation.Status != InvitationStatus.Pending)
            throw new ConflictException($"Only pending invitations can be cancelled (current status: {invitation.Status}).");

        var now = UtcNow;
        invitation.Status = InvitationStatus.Cancelled;
        invitation.RespondedAt = now;
        invitation.AddDomainEvent(new ProjectInvitationCancelledDomainEvent(
            invitation.InvitationId,
            invitation.ProjectId,
            invitation.Project.Title,
            invitation.StudentId,
            actorStudentId > 0 ? actorStudentId : invitation.SenderId,
            "Platform Administrator"));

        await db.SaveChangesAsync(ct);

        await auditLog.RecordAsync(
            "AdminInvitationCancelled",
            "ProjectInvitation",
            invitation.InvitationId.ToString(),
            oldValues: new { Status = nameof(InvitationStatus.Pending), invitation.ProjectId, invitation.StudentId },
            newValues: new { Status = nameof(InvitationStatus.Cancelled), Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim() },
            actorStudentIdOverride: actorStudentId > 0 ? actorStudentId : null,
            ct: ct);

        return new ProjectInvitationDto(
            invitation.InvitationId,
            invitation.ProjectId,
            invitation.Project.Title,
            invitation.Project.Description,
            invitation.Project.Status,
            invitation.Project.Members.Count,
            invitation.Project.MaxTeamSize,
            invitation.StudentId,
            $"{invitation.Student.FirstName} {invitation.Student.LastName}",
            invitation.SenderId,
            $"{invitation.Sender.FirstName} {invitation.Sender.LastName}",
            invitation.Message,
            invitation.Status,
            invitation.CreatedAt,
            invitation.RespondedAt,
            invitation.ProposedRole,
            invitation.ExpiresAt,
            invitation.Student.Profile?.PhotoUrl,
            invitation.Sender.Profile?.PhotoUrl,
            invitation.Project.CoverImageUrl,
            invitation.Student.Faculty?.Name,
            invitation.Student.Faculty?.University?.Name,
            false);
    }

    #endregion
}
