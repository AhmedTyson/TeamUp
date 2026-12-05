using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TeamUp.Application.Common.Events;
using TeamUp.Application.Common.Exceptions;
using TeamUp.Application.Common.Interfaces;
using TeamUp.Application.Gamification.EventHandlers;
using TeamUp.Application.Projects;
using TeamUp.Application.Projects.Validators;
using TeamUp.Application.Services;
using TeamUp.Domain.Entities;
using TeamUp.Domain.Enums;
using TeamUp.Domain.Events;
using TeamUp.Infrastructure.EventDispatching;
using TeamUp.Infrastructure.Persistence;

namespace TeamUp.UnitTests;

public sealed class ProjectInvitationServiceTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public ProjectInvitationServiceTests()
    {
        _conn.Open();
        using var db = CreateDb();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _conn.Dispose();

    private AppDbContext CreateDb(IDomainEventDispatcher? dispatcher = null) => new(
        new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_conn)
            .Options,
        dispatcher);

    private (AppDbContext Db, ProjectInvitationService Service) CreateDbAndServiceWithNotifications()
    {
        var services = new ServiceCollection();
        services.AddScoped<IAppDbContext>(_ => CreateDb());
        services.AddScoped<IDomainEventHandler<ProjectInvitationSentDomainEvent>, ProjectInvitationSentDomainEventHandler>();
        services.AddScoped<IDomainEventHandler<ProjectInvitationsBulkSentDomainEvent>, ProjectInvitationsBulkSentDomainEventHandler>();
        services.AddScoped<IDomainEventHandler<ProjectInvitationRespondedDomainEvent>, ProjectInvitationRespondedDomainEventHandler>();
        services.AddScoped<IDomainEventHandler<ProjectInvitationCancelledDomainEvent>, ProjectInvitationCancelledDomainEventHandler>();
        services.AddSingleton<IDomainEventDispatcher>(sp => new DomainEventDispatcher(sp, NullLogger<DomainEventDispatcher>.Instance));
        var sp = services.BuildServiceProvider();
        var dispatcher = sp.GetRequiredService<IDomainEventDispatcher>();
        var db = CreateDb(dispatcher);
        return (db, new ProjectInvitationService(db));
    }

    private async Task<(int OwnerId, int Candidate1Id, int Candidate2Id, int AdminId, int ProjectId)> SeedScenarioAsync(
        AppDbContext db,
        int maxTeamSize = 3,
        ProjectStatus status = ProjectStatus.Recruiting)
    {
        var uni = new University { Name = "Cairo University", City = "Cairo", Country = "Egypt" };
        var fac = new Faculty { Name = "Engineering", Code = "ENG", University = uni };
        db.Faculties.Add(fac);
        await db.SaveChangesAsync();

        var owner = new Student { Email = "owner@cu.edu.eg", PasswordHash = "h", FirstName = "Omar", LastName = "Lead", AcademicYear = 4, FacultyId = fac.FacultyId };
        var c1 = new Student { Email = "c1@cu.edu.eg", PasswordHash = "h", FirstName = "Sara", LastName = "Dev", AcademicYear = 3, FacultyId = fac.FacultyId };
        var c2 = new Student { Email = "c2@cu.edu.eg", PasswordHash = "h", FirstName = "Ali", LastName = "ML", AcademicYear = 3, FacultyId = fac.FacultyId };
        var admin = new Student { Email = "admin@cu.edu.eg", PasswordHash = "h", FirstName = "Sys", LastName = "Admin", AcademicYear = 4, Role = UserRole.PlatformAdmin, FacultyId = fac.FacultyId };
        db.Students.AddRange(owner, c1, c2, admin);
        await db.SaveChangesAsync();

        var project = new Project
        {
            Title = "Smart Campus",
            Description = "IoT and AI platform",
            MaxTeamSize = maxTeamSize,
            CreatorId = owner.StudentId,
            Status = status
        };
        project.Members.Add(new ProjectMember { StudentId = owner.StudentId, Role = "Team Lead" });
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        return (owner.StudentId, c1.StudentId, c2.StudentId, admin.StudentId, project.ProjectId);
    }

    [Fact]
    public async Task SendInvitation_ValidRequest_CreatesPendingAndSendsNotification()
    {
        var (db, service) = CreateDbAndServiceWithNotifications();
        await using var _ = db;
        var (ownerId, c1Id, _, _, projectId) = await SeedScenarioAsync(db);

        var dto = await service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c1Id, "Join us!"));

        Assert.Equal(InvitationStatus.Pending, dto.Status);
        Assert.Equal(ownerId, dto.SenderId);
        Assert.Equal(c1Id, dto.StudentId);
        Assert.Equal("Join us!", dto.Message);

        await using var verifyDb = CreateDb();
        var notif = await verifyDb.Notifications.FirstOrDefaultAsync(n => n.StudentId == c1Id);
        Assert.NotNull(notif);
        Assert.Contains("Smart Campus", notif.Message);
    }

    [Fact]
    public async Task SendInvitation_NonOwner_ThrowsForbidden_AndCreatesNoNotification()
    {
        var (db, service) = CreateDbAndServiceWithNotifications();
        await using var _ = db;
        var (_, c1Id, c2Id, _, projectId) = await SeedScenarioAsync(db);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.SendInvitationAsync(c1Id, projectId, new SendProjectInvitationRequest(c2Id)));

        await using var verifyDb = CreateDb();
        Assert.Empty(await verifyDb.Notifications.ToListAsync());
        Assert.Empty(await verifyDb.ProjectInvitations.ToListAsync());
    }

    [Fact]
    public async Task SendInvitation_InvalidProjectOrStudent_ThrowsNotFoundOrBadRequest()
    {
        await using var db = CreateDb();
        var (ownerId, _, _, adminId, projectId) = await SeedScenarioAsync(db);
        var service = new ProjectInvitationService(db);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.SendInvitationAsync(ownerId, 99999, new SendProjectInvitationRequest(1)));

        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(99999)));

        await Assert.ThrowsAsync<BadRequestException>(() =>
            service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(adminId)));
    }

    [Fact]
    public async Task SendInvitation_ExistingMemberOrClosedOrFullProject_ThrowsConflict()
    {
        await using var db = CreateDb();
        var (ownerId, c1Id, c2Id, _, projectId) = await SeedScenarioAsync(db, maxTeamSize: 1);
        var service = new ProjectInvitationService(db);

        // Full project (maxTeamSize == 1, owner is member)
        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c1Id)));

        // Closed project
        var closed = new Project { Title = "Closed", Description = "Closed", MaxTeamSize = 5, CreatorId = ownerId, Status = ProjectStatus.InProgress };
        closed.Members.Add(new ProjectMember { StudentId = ownerId, Role = "Team Lead" });
        db.Projects.Add(closed);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SendInvitationAsync(ownerId, closed.ProjectId, new SendProjectInvitationRequest(c1Id)));

        // Already a member
        var open = new Project { Title = "Open", Description = "Open", MaxTeamSize = 5, CreatorId = ownerId, Status = ProjectStatus.Recruiting };
        open.Members.Add(new ProjectMember { StudentId = ownerId, Role = "Team Lead" });
        open.Members.Add(new ProjectMember { StudentId = c1Id, Role = "Member" });
        db.Projects.Add(open);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SendInvitationAsync(ownerId, open.ProjectId, new SendProjectInvitationRequest(c1Id)));
        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SendInvitationAsync(ownerId, open.ProjectId, new SendProjectInvitationRequest(ownerId)));

        // Active application blocks invitation
        db.ProjectApplications.Add(new ProjectApplication { ProjectId = open.ProjectId, StudentId = c2Id, Status = ApplicationStatus.Pending });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SendInvitationAsync(ownerId, open.ProjectId, new SendProjectInvitationRequest(c2Id)));
    }

    [Fact]
    public async Task SendInvitation_DuplicatePending_ThrowsConflict()
    {
        await using var db = CreateDb();
        var (ownerId, c1Id, _, _, projectId) = await SeedScenarioAsync(db);
        var service = new ProjectInvitationService(db);

        await service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c1Id));
        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c1Id)));
    }

    [Fact]
    public async Task SendBulkInvitations_ValidAndInvalidCases_HandledAtomically()
    {
        var (db, service) = CreateDbAndServiceWithNotifications();
        await using var _ = db;
        var (ownerId, c1Id, c2Id, _, projectId) = await SeedScenarioAsync(db, maxTeamSize: 3);

        // Exceeds open seats (2 open seats, 3 distinct? Here test invalid student rolls back all)
        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.SendBulkInvitationsAsync(ownerId, projectId, new BulkSendProjectInvitationRequest([c1Id, 99999], "Hi")));
        Assert.Empty(await db.ProjectInvitations.ToListAsync());
        Assert.Empty(await db.Notifications.ToListAsync());

        // Deduplicates duplicate student IDs and succeeds for 2 open seats
        var results = await service.SendBulkInvitationsAsync(
            ownerId,
            projectId,
            new BulkSendProjectInvitationRequest([c1Id, c1Id, c2Id], "Welcome aboard"));

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Equal(InvitationStatus.Pending, r.Status));

        await using var verifyDb = CreateDb();
        Assert.Equal(2, await verifyDb.Notifications.CountAsync());
    }

    [Fact]
    public async Task AcceptAndRejectAndCancel_LifecycleAndNotifications_WorkCorrectly()
    {
        var (db, service) = CreateDbAndServiceWithNotifications();
        await using var _ = db;
        var (ownerId, c1Id, c2Id, _, projectId) = await SeedScenarioAsync(db, maxTeamSize: 3);

        var inv1 = await service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c1Id));
        var inv2 = await service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c2Id));

        // Unauthorized responses
        await Assert.ThrowsAsync<ForbiddenException>(() => service.AcceptInvitationAsync(c2Id, inv1.InvitationId));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.RejectInvitationAsync(c1Id, inv2.InvitationId));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.CancelInvitationAsync(c1Id, projectId, inv1.InvitationId));

        // Accept inv1 -> creates membership once, sets RespondedAt, notifies owner
        var accepted = await service.AcceptInvitationAsync(c1Id, inv1.InvitationId);
        Assert.Equal(InvitationStatus.Accepted, accepted.Status);
        Assert.NotNull(accepted.RespondedAt);
        Assert.Equal(2, await db.ProjectMembers.CountAsync(m => m.ProjectId == projectId));

        // Invalid status transitions on accepted invitation
        await Assert.ThrowsAsync<ConflictException>(() => service.AcceptInvitationAsync(c1Id, inv1.InvitationId));
        await Assert.ThrowsAsync<ConflictException>(() => service.RejectInvitationAsync(c1Id, inv1.InvitationId));
        await Assert.ThrowsAsync<ConflictException>(() => service.CancelInvitationAsync(ownerId, projectId, inv1.InvitationId));

        // Reject inv2 -> no membership, sets RespondedAt, notifies owner
        var rejected = await service.RejectInvitationAsync(c2Id, inv2.InvitationId);
        Assert.Equal(InvitationStatus.Rejected, rejected.Status);
        Assert.NotNull(rejected.RespondedAt);
        Assert.Equal(2, await db.ProjectMembers.CountAsync(m => m.ProjectId == projectId));

        // Re-invite c2 after rejection and cancel by owner
        var inv3 = await service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c2Id, "Second try"));
        var cancelled = await service.CancelInvitationAsync(ownerId, projectId, inv3.InvitationId);
        Assert.Equal(InvitationStatus.Cancelled, cancelled.Status);
        Assert.NotNull(cancelled.RespondedAt);
        await Assert.ThrowsAsync<ConflictException>(() => service.AcceptInvitationAsync(c2Id, inv3.InvitationId));

        await using var verifyDb = CreateDb();
        var ownerNotifs = await verifyDb.Notifications.Where(n => n.StudentId == ownerId).ToListAsync();
        Assert.Equal(2, ownerNotifs.Count); // 1 accepted + 1 rejected
    }

    [Fact]
    public async Task AcceptInvitation_WithdrawsPendingApplication_ForConsistency()
    {
        await using var db = CreateDb();
        var (ownerId, c1Id, _, _, projectId) = await SeedScenarioAsync(db, maxTeamSize: 3);
        var service = new ProjectInvitationService(db);

        var inv = await service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c1Id));
        // Simulate a pending application created concurrently before acceptance
        db.ProjectApplications.Add(new ProjectApplication { ProjectId = projectId, StudentId = c1Id, Status = ApplicationStatus.Pending });
        await db.SaveChangesAsync();

        await service.AcceptInvitationAsync(c1Id, inv.InvitationId);

        var app = await db.ProjectApplications.FirstAsync(a => a.ProjectId == projectId && a.StudentId == c1Id);
        Assert.Equal(ApplicationStatus.Withdrawn, app.Status);
        Assert.Null(app.DeletedAt);
    }

    [Fact]
    public async Task PendingInvitations_ReserveSeats_AndRejectOrCancelReleasesSeats()
    {
        await using var db = CreateDb();
        var (ownerId, c1Id, c2Id, _, projectId) = await SeedScenarioAsync(db, maxTeamSize: 2);
        var service = new ProjectInvitationService(db);

        // 1 open seat: inviting c1 reserves the last seat
        var inv1 = await service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c1Id));

        // Inviting c2 while inv1 is pending exceeds reserved capacity
        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c2Id)));

        // Bulk inviting c2 also blocked while seat is reserved
        await Assert.ThrowsAsync<ConflictException>(() =>
            service.SendBulkInvitationsAsync(ownerId, projectId, new BulkSendProjectInvitationRequest([c2Id])));

        // Cancelling inv1 releases the reserved seat, allowing c2 to be invited
        await service.CancelInvitationAsync(ownerId, projectId, inv1.InvitationId);
        var inv2 = await service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c2Id));
        Assert.Equal(InvitationStatus.Pending, inv2.Status);

        // Rejecting inv2 also releases the reserved seat, allowing c1 to be invited
        await service.RejectInvitationAsync(c2Id, inv2.InvitationId);
        var inv3 = await service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c1Id));
        Assert.Equal(InvitationStatus.Pending, inv3.Status);
    }

    [Fact]
    public void InvitationValidators_ValidateInputs()
    {
        var singleValidator = new SendProjectInvitationRequestValidator();
        Assert.True(singleValidator.Validate(new SendProjectInvitationRequest(1, "Hello")).IsValid);
        Assert.False(singleValidator.Validate(new SendProjectInvitationRequest(0, "Hello")).IsValid);
        Assert.False(singleValidator.Validate(new SendProjectInvitationRequest(1, new string('x', 501))).IsValid);

        var bulkValidator = new BulkSendProjectInvitationRequestValidator();
        Assert.True(bulkValidator.Validate(new BulkSendProjectInvitationRequest([1, 2], "Hi")).IsValid);
        Assert.False(bulkValidator.Validate(new BulkSendProjectInvitationRequest([], "Hi")).IsValid);
        Assert.False(bulkValidator.Validate(new BulkSendProjectInvitationRequest([1, 0], "Hi")).IsValid);
        Assert.False(bulkValidator.Validate(new BulkSendProjectInvitationRequest(Enumerable.Range(1, 21).ToList())).IsValid);
        Assert.False(singleValidator.Validate(new SendProjectInvitationRequest(1, "Hi", new string('r', 61))).IsValid);
        Assert.False(singleValidator.Validate(new SendProjectInvitationRequest(1, "Hi", "Dev", 0)).IsValid);
        Assert.False(singleValidator.Validate(new SendProjectInvitationRequest(1, "Hi", "Dev", 91)).IsValid);
    }

    [Fact]
    public async Task Queries_AndNotificationType_AndProposedRole_AndCancelNotification_Work()
    {
        var (db, service) = CreateDbAndServiceWithNotifications();
        await using var _ = db;
        var (ownerId, c1Id, c2Id, _, projectId) = await SeedScenarioAsync(db, maxTeamSize: 4);

        var sent = await service.SendInvitationAsync(
            ownerId, projectId, new SendProjectInvitationRequest(c1Id, "Build APIs", "Backend Lead", 10));
        Assert.Equal("Backend Lead", sent.ProposedRole);
        Assert.NotNull(sent.ExpiresAt);
        Assert.False(sent.IsExpired);
        Assert.NotNull(sent.ProjectCoverImageUrl);

        var projectList = await service.GetProjectInvitationsAsync(ownerId, projectId, InvitationStatus.Pending);
        Assert.Single(projectList);
        Assert.Equal("Backend Lead", projectList[0].ProposedRole);

        var myList = await service.GetMyInvitationsAsync(c1Id, InvitationStatus.Pending);
        Assert.Single(myList);
        Assert.Equal(1, await service.GetMyPendingCountAsync(c1Id));

        await service.AcceptInvitationAsync(c1Id, sent.InvitationId);
        var member = await db.ProjectMembers.FirstAsync(m => m.ProjectId == projectId && m.StudentId == c1Id);
        Assert.Equal("Backend Lead", member.Role);

        var inv2 = await service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c2Id, "ML task", "ML Engineer"));
        await service.CancelInvitationAsync(ownerId, projectId, inv2.InvitationId);

        await using var verifyDb = CreateDb();
        var allNotifs = await verifyDb.Notifications.ToListAsync();
        Assert.All(allNotifs, n => Assert.Equal(NotificationType.ProjectInvitation, n.Type));
        Assert.Contains(allNotifs, n => n.StudentId == c2Id && n.Title == "Project Invitation Cancelled");
    }

    [Fact]
    public async Task BulkInvite_ConflictMessageUsesStudentFullName_NotRawDatabaseId()
    {
        await using var db = CreateDb();
        var (ownerId, c1Id, c2Id, _, projectId) = await SeedScenarioAsync(db, maxTeamSize: 4);
        var service = new ProjectInvitationService(db);

        await service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c1Id));

        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            service.SendBulkInvitationsAsync(ownerId, projectId, new BulkSendProjectInvitationRequest([c1Id, c2Id])));
        Assert.Contains("Sara Dev", ex.Message);
        Assert.DoesNotContain($"student {c1Id}", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class MutableTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    [Fact]
    public async Task ExpiredInvitation_CannotBeAccepted_DoesNotReserveSeat_AndAllowsReInvite()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        await using var db = CreateDb();
        var (ownerId, c1Id, c2Id, _, projectId) = await SeedScenarioAsync(db, maxTeamSize: 2);
        var service = new ProjectInvitationService(db, clock);

        var inv1 = await service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c1Id, "Short window", "Dev", ExpiresInDays: 2));
        Assert.Equal(1, await service.GetMyPendingCountAsync(c1Id));

        // Advance past expiration window
        clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(0, await service.GetMyPendingCountAsync(c1Id));

        await Assert.ThrowsAsync<ConflictException>(() => service.AcceptInvitationAsync(c1Id, inv1.InvitationId));

        // Seat is released so c2 can be invited even while inv1 expired
        var reInvite = await service.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c1Id, "Renewed", "Dev", ExpiresInDays: 7));
        Assert.Equal(InvitationStatus.Pending, reInvite.Status);
        Assert.NotEqual(inv1.InvitationId, reInvite.InvitationId);

        var oldInv = await db.ProjectInvitations.FirstAsync(i => i.InvitationId == inv1.InvitationId);
        Assert.Equal(InvitationStatus.Cancelled, oldInv.Status);
    }

    [Fact]
    public async Task CrossFeatureGuards_ProjectServiceAndRecommendations_StayConsistentWithInvitations()
    {
        await using var db = CreateDb();
        var (ownerId, c1Id, c2Id, _, projectId) = await SeedScenarioAsync(db, maxTeamSize: 2);
        var skill = new Skill { Name = "Python", Category = "AI" };
        db.Skills.Add(skill);
        await db.SaveChangesAsync();
        db.ProjectRequiredSkills.Add(new ProjectRequiredSkill { ProjectId = projectId, SkillId = skill.SkillId, RequiredLevel = ProficiencyLevel.Intermediate, IsMandatory = true });
        db.StudentSkills.Add(new StudentSkill { StudentId = c1Id, SkillId = skill.SkillId, ProficiencyLevel = ProficiencyLevel.Proficient, YearsOfExperience = 2m });
        db.StudentSkills.Add(new StudentSkill { StudentId = c2Id, SkillId = skill.SkillId, ProficiencyLevel = ProficiencyLevel.Intermediate, YearsOfExperience = 1m });
        await db.SaveChangesAsync();

        var invSvc = new ProjectInvitationService(db);
        var projSvc = new ProjectService(db);
        var recSvc = new ProjectRecommendationService(db);

        // c2 applies before c1 is invited
        var c2App = await projSvc.ApplyAsync(c2Id, projectId, new CreateProjectApplicationRequest("Interested"), CancellationToken.None);
        // Invite c1 reserves the only open seat (1 member + 1 pending = 2 == maxTeamSize)
        var inv1 = await invSvc.SendInvitationAsync(ownerId, projectId, new SendProjectInvitationRequest(c1Id));

        // c1 cannot submit duplicate application while pending invitation exists
        await Assert.ThrowsAsync<ConflictException>(() =>
            projSvc.ApplyAsync(c1Id, projectId, new CreateProjectApplicationRequest("Applying too"), CancellationToken.None));

        // Reviewing c2's application as Accepted is blocked while c1 holds reserved seat
        await Assert.ThrowsAsync<ConflictException>(() =>
            projSvc.ReviewApplicationAsync(ownerId, projectId, c2App.ApplicationId, new ReviewProjectApplicationRequest(ApplicationStatus.Accepted), CancellationToken.None));

        // Shrinking MaxTeamSize below members + pending invitations is rejected
        await Assert.ThrowsAsync<ConflictException>(() =>
            projSvc.UpdateProjectAsync(ownerId, projectId, new UpdateProjectRequest(null, null, null, 1), CancellationToken.None));

        // Recommendations tag c1 as HasPendingInvitation=true when includeInvited=true, exclude when false
        var recsWith = await recSvc.GetRecommendedCandidatesForProjectAsync(ownerId, projectId, includeInvited: true);
        var c1Rec = Assert.Single(recsWith);
        Assert.Equal(c1Id, c1Rec.StudentId);
        Assert.True(c1Rec.HasPendingInvitation);
        Assert.Equal(inv1.InvitationId, c1Rec.PendingInvitationId);

        var recsWithout = await recSvc.GetRecommendedCandidatesForProjectAsync(ownerId, projectId, includeInvited: false);
        Assert.Empty(recsWithout);

        // Student->Project recommendations exclude projects that already sent a pending invite
        var projRecs = await recSvc.GetRecommendedProjectsForStudentAsync(c1Id);
        Assert.DoesNotContain(projRecs, p => p.ProjectId == projectId);

        // Moving project out of Recruiting auto-cancels pending invitations
        await projSvc.UpdateProjectAsync(ownerId, projectId, new UpdateProjectRequest(null, null, ProjectStatus.InProgress, null), CancellationToken.None);
        var refreshedInv = await db.ProjectInvitations.FirstAsync(i => i.InvitationId == inv1.InvitationId);
        Assert.Equal(InvitationStatus.Cancelled, refreshedInv.Status);

        // Deleting project soft-deletes its invitations
        await projSvc.DeleteProjectAsync(ownerId, projectId, CancellationToken.None);
        Assert.Empty(await db.ProjectInvitations.Where(i => i.ProjectId == projectId).ToListAsync());
    }
}
