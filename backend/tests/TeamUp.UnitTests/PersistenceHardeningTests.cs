// Date: 2026-11-26
// Purpose: Unit tests for EF Core 11 persistence hardening: HasSentinel bool persistence, SqliteDevSchemaPatcher legacy upgrades (ScoreTransaction CHECK constraint + nullable Student/StoredImage), and post-commit domain event dispatch.

using System.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TeamUp.Application.Common.Events;
using TeamUp.Application.Common.Interfaces;
using TeamUp.Application.Gamification.EventHandlers;
using TeamUp.Domain.Common;
using TeamUp.Domain.Entities;
using TeamUp.Domain.Enums;
using TeamUp.Domain.Events;
using TeamUp.Infrastructure.Persistence;

namespace TeamUp.UnitTests;

public sealed class PersistenceHardeningTests
{
    private sealed class RecordingDispatcher : IDomainEventDispatcher
    {
        public List<IDomainEvent> Dispatched { get; } = [];
        public Func<IDomainEvent, Task>? OnDispatch { get; set; }

        public async Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default)
        {
            foreach (var evt in domainEvents)
            {
                Dispatched.Add(evt);
                if (OnDispatch is not null)
                    await OnDispatch(evt);
            }
        }
    }

    [Fact]
    public async Task HasSentinel_AllowsPersistingExplicitFalse_ForEventIsPublicAndStudentEmailPrefs()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var uni = new University { Name = "Sentinel U", City = "Cairo", Country = "Egypt" };
        var fac = new Faculty { Name = "CS", Code = "CS", University = uni };
        db.Faculties.Add(fac);
        await db.SaveChangesAsync();

        var student = new Student
        {
            Email = "optout@cu.edu.eg",
            PasswordHash = "hash",
            FirstName = "Opt",
            LastName = "Out",
            AcademicYear = 2,
            FacultyId = fac.FacultyId,
            EmailNotificationsEnabled = false,
            ReceiveLeaderboardDigests = false,
            ReceiveProjectMatchEmails = false,
        };
        db.Students.Add(student);

        var org = new Organization { Name = "Sentinel Org", Description = "d", Category = "Tech" };
        db.Organizations.Add(org);
        await db.SaveChangesAsync();

        var ev = new Event
        {
            Title = "Private Workshop",
            Description = "d",
            Type = EventType.Workshop,
            Location = "Lab",
            StartDate = DateTime.UtcNow.AddDays(1),
            EndDate = DateTime.UtcNow.AddDays(1).AddHours(2),
            Capacity = 10,
            OrganizationId = org.OrganizationId,
            IsPublic = false,
        };
        db.Events.Add(ev);
        await db.SaveChangesAsync();

        db.ChangeTracker.Clear();

        var reloadedStudent = await db.Students.SingleAsync(s => s.StudentId == student.StudentId);
        Assert.False(reloadedStudent.EmailNotificationsEnabled);
        Assert.False(reloadedStudent.ReceiveLeaderboardDigests);
        Assert.False(reloadedStudent.ReceiveProjectMatchEmails);

        var reloadedEvent = await db.Events.SingleAsync(e => e.EventId == ev.EventId);
        Assert.False(reloadedEvent.IsPublic);
    }

    [Fact]
    public async Task SqliteDevSchemaPatcher_UpgradesLegacyScoreTransactionCheckAndStoredImageNullability()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE "University" ("UniversityId" INTEGER PRIMARY KEY AUTOINCREMENT, "Name" TEXT NOT NULL, "City" TEXT NOT NULL, "Country" TEXT NOT NULL, "Website" TEXT NULL, "DeletedAt" TEXT NULL);
                CREATE TABLE "Faculty" ("FacultyId" INTEGER PRIMARY KEY AUTOINCREMENT, "Name" TEXT NOT NULL, "Code" TEXT NOT NULL, "UniversityId" INTEGER NOT NULL, "DeletedAt" TEXT NULL);
                CREATE TABLE "Student" ("StudentId" INTEGER PRIMARY KEY AUTOINCREMENT, "Email" TEXT NOT NULL, "PasswordHash" TEXT NOT NULL, "FirstName" TEXT NOT NULL, "LastName" TEXT NOT NULL, "AcademicYear" INTEGER NOT NULL, "Role" TEXT NOT NULL DEFAULT 'Student', "SecurityStamp" TEXT NOT NULL, "ShowEmailInDirectory" INTEGER NOT NULL DEFAULT 0, "FacultyId" INTEGER NOT NULL, "RefreshToken" TEXT NULL, "RefreshTokenExpiresAt" TEXT NULL, "PasswordResetToken" TEXT NULL, "PasswordResetTokenExpiresAt" TEXT NULL, "DeletedAt" TEXT NULL);
                CREATE TABLE "Organization" ("OrganizationId" INTEGER PRIMARY KEY AUTOINCREMENT, "Name" TEXT NOT NULL, "Description" TEXT NOT NULL, "Category" TEXT NOT NULL, "LogoUrl" TEXT NULL, "DeletedAt" TEXT NULL);
                CREATE TABLE "OrganizationMember" ("OrganizationId" INTEGER NOT NULL, "StudentId" INTEGER NOT NULL, "Role" TEXT NOT NULL, "JoinedAt" TEXT NOT NULL, "DeletedAt" TEXT NULL, PRIMARY KEY ("OrganizationId", "StudentId"));
                CREATE TABLE "MembershipApplication" ("ApplicationId" INTEGER PRIMARY KEY AUTOINCREMENT, "OrganizationId" INTEGER NOT NULL, "StudentId" INTEGER NOT NULL, "Status" TEXT NOT NULL, "AppliedAt" TEXT NOT NULL, "DeletedAt" TEXT NULL);
                CREATE TABLE "Event" ("EventId" INTEGER PRIMARY KEY AUTOINCREMENT, "Title" TEXT NOT NULL, "Description" TEXT NOT NULL, "Type" TEXT NOT NULL, "Location" TEXT NOT NULL, "StartDate" TEXT NOT NULL, "EndDate" TEXT NOT NULL, "Capacity" INTEGER NOT NULL, "OrganizationId" INTEGER NOT NULL, "RowVersion" BLOB NOT NULL, "DeletedAt" TEXT NULL);
                CREATE TABLE "Project" ("ProjectId" INTEGER PRIMARY KEY AUTOINCREMENT, "Title" TEXT NOT NULL, "Description" TEXT NOT NULL, "Status" TEXT NOT NULL, "MaxTeamSize" INTEGER NOT NULL, "CreatorId" INTEGER NOT NULL, "RowVersion" BLOB NOT NULL, "DeletedAt" TEXT NULL, "CreatedAt" TEXT NOT NULL);
                CREATE TABLE "ScoreTransaction" (
                    "TransactionId" INTEGER NOT NULL CONSTRAINT "PK_ScoreTransaction" PRIMARY KEY AUTOINCREMENT,
                    "StudentId" INTEGER NOT NULL,
                    "Points" INTEGER NOT NULL,
                    "Reason" TEXT NOT NULL,
                    "SourceType" TEXT NOT NULL,
                    "CreatedAt" TEXT NOT NULL,
                    CONSTRAINT "CK_ScoreTransaction_SourceType" CHECK ([SourceType] IN ('EventAttendance', 'TaskCompleted', 'ProjectDelivered', 'Manual')),
                    CONSTRAINT "FK_ScoreTransaction_Student_StudentId" FOREIGN KEY ("StudentId") REFERENCES "Student" ("StudentId") ON DELETE RESTRICT
                );
                CREATE TABLE "StoredImage" (
                    "StoredImageId" TEXT NOT NULL CONSTRAINT "PK_StoredImage" PRIMARY KEY,
                    "UploadedByStudentId" INTEGER NOT NULL,
                    "Content" BLOB NOT NULL,
                    "ContentType" TEXT NOT NULL,
                    "SizeBytes" INTEGER NOT NULL,
                    "UploadedAt" TEXT NOT NULL,
                    CONSTRAINT "FK_StoredImage_Student_UploadedByStudentId" FOREIGN KEY ("UploadedByStudentId") REFERENCES "Student" ("StudentId") ON DELETE RESTRICT
                );
                INSERT INTO "University" ("Name", "City", "Country") VALUES ('Cairo U', 'Giza', 'Egypt');
                INSERT INTO "Faculty" ("Name", "Code", "UniversityId") VALUES ('FCAI', 'FCAI', 1);
                INSERT INTO "Student" ("Email", "PasswordHash", "FirstName", "LastName", "AcademicYear", "SecurityStamp", "FacultyId") VALUES ('legacy@cu.edu.eg', 'h', 'Leg', 'Acy', 2, '11111111-1111-1111-1111-111111111111', 1);
                INSERT INTO "ScoreTransaction" ("StudentId", "Points", "Reason", "SourceType", "CreatedAt") VALUES (1, 25, 'Session', 'EventAttendance', '2026-01-01T00:00:00Z');
                INSERT INTO "StoredImage" ("StoredImageId", "UploadedByStudentId", "Content", "ContentType", "SizeBytes", "UploadedAt") VALUES ('00000000-0000-0000-0000-000000000099', 1, X'89504E47', 'image/png', 4, '2026-01-01T00:00:00Z');
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        await using var db = new AppDbContext(options);

        await SqliteDevSchemaPatcher.PatchAsync(db);

        // Verify legacy data survived and new AttendanceRevocation + nullable FacultyId + nullable UploadedByStudentId work.
        db.Students.Add(new Student
        {
            Email = "indie@teamup.dev",
            PasswordHash = "h",
            FirstName = "Indie",
            LastName = "Learner",
            AcademicYear = 1,
            FacultyId = null,
            AffiliationType = AffiliationType.IndependentLearner,
        });
        db.ScoreTransactions.Add(new ScoreTransaction
        {
            StudentId = 1,
            Points = -25,
            Reason = "Revoked",
            SourceType = ScoreSourceType.AttendanceRevocation,
            SourceReferenceId = 7,
        });
        db.StoredImages.Add(new StoredImage
        {
            StoredImageId = Guid.NewGuid(),
            UploadedByStudentId = null,
            Content = [1, 2, 3, 4],
            ContentType = "image/png",
            SizeBytes = 4,
        });
        await db.SaveChangesAsync();

        Assert.Equal(2, await db.Students.CountAsync());
        Assert.Equal(2, await db.ScoreTransactions.CountAsync());
        Assert.Equal(2, await db.StoredImages.CountAsync());
    }

    [Fact]
    public async Task SqliteDevSchemaPatcher_UpgradesLegacySkillLevelConstraintsToSixLevelsAndRequiredYears()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE "University" ("UniversityId" INTEGER PRIMARY KEY AUTOINCREMENT, "Name" TEXT NOT NULL, "City" TEXT NOT NULL, "Country" TEXT NOT NULL, "Website" TEXT NULL, "DeletedAt" TEXT NULL);
                CREATE TABLE "Faculty" ("FacultyId" INTEGER PRIMARY KEY AUTOINCREMENT, "Name" TEXT NOT NULL, "Code" TEXT NOT NULL, "UniversityId" INTEGER NOT NULL, "DeletedAt" TEXT NULL);
                CREATE TABLE "Student" ("StudentId" INTEGER PRIMARY KEY AUTOINCREMENT, "Email" TEXT NOT NULL, "PasswordHash" TEXT NOT NULL, "FirstName" TEXT NOT NULL, "LastName" TEXT NOT NULL, "AcademicYear" INTEGER NOT NULL, "Role" TEXT NOT NULL DEFAULT 'Student', "SecurityStamp" TEXT NOT NULL, "ShowEmailInDirectory" INTEGER NOT NULL DEFAULT 0, "FacultyId" INTEGER NULL, "RefreshToken" TEXT NULL, "RefreshTokenExpiresAt" TEXT NULL, "PasswordResetToken" TEXT NULL, "PasswordResetTokenExpiresAt" TEXT NULL, "DeletedAt" TEXT NULL);
                CREATE TABLE "Skill" ("SkillId" INTEGER PRIMARY KEY AUTOINCREMENT, "Name" TEXT NOT NULL, "Category" TEXT NOT NULL, "Description" TEXT NULL, "DeletedAt" TEXT NULL);
                CREATE TABLE "Project" ("ProjectId" INTEGER PRIMARY KEY AUTOINCREMENT, "Title" TEXT NOT NULL, "Description" TEXT NOT NULL, "Status" TEXT NOT NULL, "MaxTeamSize" INTEGER NOT NULL, "CreatorId" INTEGER NOT NULL, "RowVersion" BLOB NOT NULL, "DeletedAt" TEXT NULL, "CreatedAt" TEXT NOT NULL);
                CREATE TABLE "ScoreTransaction" ("TransactionId" INTEGER NOT NULL CONSTRAINT "PK_ScoreTransaction" PRIMARY KEY AUTOINCREMENT, "StudentId" INTEGER NOT NULL, "Points" INTEGER NOT NULL, "Reason" TEXT NOT NULL, "SourceType" TEXT NOT NULL, "SourceReferenceId" INTEGER NULL, "CreatedAt" TEXT NOT NULL);
                CREATE TABLE "StudentSkill" (
                    "StudentId" INTEGER NOT NULL,
                    "SkillId" INTEGER NOT NULL,
                    "ProficiencyLevel" TEXT NOT NULL,
                    "YearsOfExperience" decimal(3,1) NOT NULL DEFAULT 0.0,
                    "DeletedAt" TEXT NULL,
                    CONSTRAINT "PK_StudentSkill" PRIMARY KEY ("StudentId", "SkillId"),
                    CONSTRAINT "CK_StudentSkill_ProficiencyLevel" CHECK ([ProficiencyLevel] IN ('Beginner', 'Intermediate', 'Advanced')),
                    CONSTRAINT "CK_StudentSkill_Years" CHECK ([YearsOfExperience] >= 0),
                    CONSTRAINT "FK_StudentSkill_Skill_SkillId" FOREIGN KEY ("SkillId") REFERENCES "Skill" ("SkillId") ON DELETE RESTRICT,
                    CONSTRAINT "FK_StudentSkill_Student_StudentId" FOREIGN KEY ("StudentId") REFERENCES "Student" ("StudentId") ON DELETE RESTRICT
                );
                CREATE TABLE "ProjectRequiredSkill" (
                    "ProjectId" INTEGER NOT NULL,
                    "SkillId" INTEGER NOT NULL,
                    "RequiredLevel" TEXT NOT NULL,
                    "IsMandatory" INTEGER NOT NULL,
                    "DeletedAt" TEXT NULL,
                    CONSTRAINT "PK_ProjectRequiredSkill" PRIMARY KEY ("ProjectId", "SkillId"),
                    CONSTRAINT "CK_ProjectRequiredSkill_RequiredLevel" CHECK ([RequiredLevel] IN ('Beginner', 'Intermediate', 'Advanced')),
                    CONSTRAINT "FK_ProjectRequiredSkill_Project_ProjectId" FOREIGN KEY ("ProjectId") REFERENCES "Project" ("ProjectId") ON DELETE RESTRICT,
                    CONSTRAINT "FK_ProjectRequiredSkill_Skill_SkillId" FOREIGN KEY ("SkillId") REFERENCES "Skill" ("SkillId") ON DELETE RESTRICT
                );
                INSERT INTO "University" ("Name", "City", "Country") VALUES ('Cairo U', 'Giza', 'Egypt');
                INSERT INTO "Faculty" ("Name", "Code", "UniversityId") VALUES ('FCAI', 'FCAI', 1);
                INSERT INTO "Student" ("Email", "PasswordHash", "FirstName", "LastName", "AcademicYear", "SecurityStamp", "FacultyId") VALUES ('skill@cu.edu.eg', 'h', 'Skill', 'User', 3, '11111111-1111-1111-1111-111111111112', 1);
                INSERT INTO "Skill" ("Name", "Category") VALUES ('C#', 'Backend'), ('React', 'Frontend'), ('Rust', 'Systems'), ('SQL', 'Data');
                INSERT INTO "Project" ("Title", "Description", "Status", "MaxTeamSize", "CreatorId", "RowVersion", "CreatedAt") VALUES ('Legacy Squad', 'Desc', 'Recruiting', 4, 1, X'01', '2026-01-01T00:00:00Z');
                INSERT INTO "StudentSkill" ("StudentId", "SkillId", "ProficiencyLevel", "YearsOfExperience") VALUES (1, 1, 'Intermediate', 2.0);
                INSERT INTO "ProjectRequiredSkill" ("ProjectId", "SkillId", "RequiredLevel", "IsMandatory") VALUES (1, 1, 'Advanced', 1);
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        await using var db = new AppDbContext(options);

        await SqliteDevSchemaPatcher.PatchAsync(db);
        // Second call must remain idempotent.
        await SqliteDevSchemaPatcher.PatchAsync(db);

        db.StudentSkills.AddRange(
            new StudentSkill { StudentId = 1, SkillId = 2, ProficiencyLevel = ProficiencyLevel.Elementary, YearsOfExperience = 0.5m },
            new StudentSkill { StudentId = 1, SkillId = 3, ProficiencyLevel = ProficiencyLevel.Proficient, YearsOfExperience = 2.5m },
            new StudentSkill { StudentId = 1, SkillId = 4, ProficiencyLevel = ProficiencyLevel.Expert, YearsOfExperience = 5.0m });
        db.ProjectRequiredSkills.AddRange(
            new ProjectRequiredSkill { ProjectId = 1, SkillId = 2, RequiredLevel = ProficiencyLevel.Elementary, IsMandatory = false, RequiredYearsOfExperience = null },
            new ProjectRequiredSkill { ProjectId = 1, SkillId = 3, RequiredLevel = ProficiencyLevel.Proficient, IsMandatory = true, RequiredYearsOfExperience = 2.5m },
            new ProjectRequiredSkill { ProjectId = 1, SkillId = 4, RequiredLevel = ProficiencyLevel.Expert, IsMandatory = true, RequiredYearsOfExperience = 4.0m });
        await db.SaveChangesAsync();

        Assert.Equal(4, await db.StudentSkills.CountAsync());
        Assert.Equal(4, await db.ProjectRequiredSkills.CountAsync());
        var rustReq = await db.ProjectRequiredSkills.SingleAsync(x => x.ProjectId == 1 && x.SkillId == 3);
        Assert.Equal(ProficiencyLevel.Proficient, rustReq.RequiredLevel);
        Assert.Equal(2.5m, rustReq.RequiredYearsOfExperience);

        // Negative required years must still be rejected by the rebuilt CHECK constraint.
        await using var badCmd = conn.CreateCommand();
        badCmd.CommandText = "UPDATE \"ProjectRequiredSkill\" SET \"RequiredYearsOfExperience\" = -1.0 WHERE \"ProjectId\" = 1 AND \"SkillId\" = 1;";
        await Assert.ThrowsAsync<SqliteException>(() => badCmd.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task SqliteDevSchemaPatcher_UpgradesLegacyNotificationCheckAndProjectInvitationColumns()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE "University" ("UniversityId" INTEGER PRIMARY KEY AUTOINCREMENT, "Name" TEXT NOT NULL, "City" TEXT NOT NULL, "Country" TEXT NOT NULL, "Website" TEXT NULL, "DeletedAt" TEXT NULL);
                CREATE TABLE "Faculty" ("FacultyId" INTEGER PRIMARY KEY AUTOINCREMENT, "Name" TEXT NOT NULL, "Code" TEXT NOT NULL, "UniversityId" INTEGER NOT NULL, "DeletedAt" TEXT NULL);
                CREATE TABLE "Student" ("StudentId" INTEGER PRIMARY KEY AUTOINCREMENT, "Email" TEXT NOT NULL, "PasswordHash" TEXT NOT NULL, "FirstName" TEXT NOT NULL, "LastName" TEXT NOT NULL, "AcademicYear" INTEGER NOT NULL, "Role" TEXT NOT NULL DEFAULT 'Student', "SecurityStamp" TEXT NOT NULL, "ShowEmailInDirectory" INTEGER NOT NULL DEFAULT 0, "FacultyId" INTEGER NULL, "RefreshToken" TEXT NULL, "RefreshTokenExpiresAt" TEXT NULL, "PasswordResetToken" TEXT NULL, "PasswordResetTokenExpiresAt" TEXT NULL, "DeletedAt" TEXT NULL);
                CREATE TABLE "Project" ("ProjectId" INTEGER PRIMARY KEY AUTOINCREMENT, "Title" TEXT NOT NULL, "Description" TEXT NOT NULL, "Status" TEXT NOT NULL, "MaxTeamSize" INTEGER NOT NULL, "CreatorId" INTEGER NOT NULL, "RowVersion" BLOB NOT NULL, "DeletedAt" TEXT NULL, "CreatedAt" TEXT NOT NULL);
                CREATE TABLE "ScoreTransaction" ("TransactionId" INTEGER NOT NULL CONSTRAINT "PK_ScoreTransaction" PRIMARY KEY AUTOINCREMENT, "StudentId" INTEGER NOT NULL, "Points" INTEGER NOT NULL, "Reason" TEXT NOT NULL, "SourceType" TEXT NOT NULL, "SourceReferenceId" INTEGER NULL, "CreatedAt" TEXT NOT NULL);
                CREATE TABLE "Notification" (
                    "NotificationId" INTEGER NOT NULL CONSTRAINT "PK_Notification" PRIMARY KEY AUTOINCREMENT,
                    "StudentId" INTEGER NOT NULL,
                    "Title" TEXT NOT NULL,
                    "Message" TEXT NOT NULL,
                    "Type" TEXT NOT NULL,
                    "IsRead" INTEGER NOT NULL DEFAULT 0,
                    "CreatedAt" TEXT NOT NULL,
                    "DeletedAt" TEXT NULL,
                    CONSTRAINT "CK_Notification_Type" CHECK ([Type] IN ('ApplicationStatus', 'TaskAssigned', 'BadgeEarned', 'EventReminder')),
                    CONSTRAINT "FK_Notification_Student_StudentId" FOREIGN KEY ("StudentId") REFERENCES "Student" ("StudentId") ON DELETE RESTRICT
                );
                CREATE TABLE "ProjectInvitation" (
                    "InvitationId" INTEGER PRIMARY KEY AUTOINCREMENT,
                    "ProjectId" INTEGER NOT NULL,
                    "StudentId" INTEGER NOT NULL,
                    "SenderId" INTEGER NOT NULL,
                    "Message" TEXT NULL,
                    "Status" TEXT NOT NULL DEFAULT 'Pending',
                    "CreatedAt" TEXT NOT NULL,
                    "RespondedAt" TEXT NULL,
                    "DeletedAt" TEXT NULL
                );
                INSERT INTO "University" ("Name", "City", "Country") VALUES ('Cairo U', 'Giza', 'Egypt');
                INSERT INTO "Faculty" ("Name", "Code", "UniversityId") VALUES ('FCAI', 'FCAI', 1);
                INSERT INTO "Student" ("Email", "PasswordHash", "FirstName", "LastName", "AcademicYear", "SecurityStamp", "FacultyId") VALUES ('a@cu.edu.eg', 'h', 'A', 'One', 3, '11111111-1111-1111-1111-111111111113', 1);
                INSERT INTO "Student" ("Email", "PasswordHash", "FirstName", "LastName", "AcademicYear", "SecurityStamp", "FacultyId") VALUES ('b@cu.edu.eg', 'h', 'B', 'Two', 3, '11111111-1111-1111-1111-111111111114', 1);
                INSERT INTO "Project" ("Title", "Description", "Status", "MaxTeamSize", "CreatorId", "RowVersion", "CreatedAt") VALUES ('Legacy Inv', 'Desc', 'Recruiting', 4, 1, X'01', '2026-01-01T00:00:00Z');
                INSERT INTO "Notification" ("StudentId", "Title", "Message", "Type", "IsRead", "CreatedAt") VALUES (1, 'Old', 'Old msg', 'TaskAssigned', 0, '2026-01-01T00:00:00Z');
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        await using var db = new AppDbContext(options);

        await SqliteDevSchemaPatcher.PatchAsync(db);
        await SqliteDevSchemaPatcher.PatchAsync(db);

        db.Notifications.Add(new Notification
        {
            StudentId = 2,
            Title = "New Project Invitation",
            Message = "Join squad",
            Type = NotificationType.ProjectInvitation,
        });
        db.ProjectInvitations.Add(new ProjectInvitation
        {
            ProjectId = 1,
            StudentId = 2,
            SenderId = 1,
            ProposedRole = "ML Engineer",
            ExpiresAt = DateTime.UtcNow.AddDays(14),
        });
        await db.SaveChangesAsync();

        Assert.Equal(2, await db.Notifications.CountAsync());
        var inv = await db.ProjectInvitations.SingleAsync();
        Assert.Equal("ML Engineer", inv.ProposedRole);
        Assert.NotNull(inv.ExpiresAt);
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_DefersDomainEventsUntilAfterCommit()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var dispatcher = new RecordingDispatcher();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        await using var db = new AppDbContext(options, dispatcher);
        await db.Database.EnsureCreatedAsync();

        bool? sawOpenTxDuringDispatch = null;
        dispatcher.OnDispatch = _ =>
        {
            sawOpenTxDuringDispatch = db.Database.CurrentTransaction is not null;
            return Task.CompletedTask;
        };

        await db.ExecuteInTransactionAsync(IsolationLevel.Serializable, async ct =>
        {
            var uni = new University { Name = "Tx Uni", City = "Cairo", Country = "Egypt" };
            uni.AddDomainEvent(new WaitlistPromotedDomainEvent(1, 2, "Workshop"));
            db.Universities.Add(uni);
            await db.SaveChangesAsync(ct);

            // While inside transaction before commit, event must not have been dispatched yet!
            Assert.Empty(dispatcher.Dispatched);
        });

        Assert.Single(dispatcher.Dispatched);
        Assert.False(sawOpenTxDuringDispatch);
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WhenBeginTransactionFails_ResetsDeferredDomainEventsFlag()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var dispatcher = new RecordingDispatcher();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        await using var db = new AppDbContext(options, dispatcher);
        await db.Database.EnsureCreatedAsync();

        // Force db.Database.BeginTransactionAsync to throw by holding an active native transaction.
        await using (var blockingTx = await conn.BeginTransactionAsync())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                db.ExecuteInTransactionAsync(IsolationLevel.Serializable, _ => Task.CompletedTask));
            await blockingTx.RollbackAsync();
        }

        // Subsequent non-transactional SaveChangesAsync must still dispatch domain events immediately.
        var uni = new University { Name = "Recovered Uni", City = "Cairo", Country = "Egypt" };
        uni.AddDomainEvent(new WaitlistPromotedDomainEvent(10, 20, "Recovery Workshop"));
        db.Universities.Add(uni);
        await db.SaveChangesAsync();

        Assert.Single(dispatcher.Dispatched);
    }

    [Fact]
    public async Task PostCommitDomainEventHandlerFailure_DoesNotFailCommittedTransaction()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        var dispatcher = new RecordingDispatcher { OnDispatch = _ => throw new InvalidOperationException("SMTP down") };
        await using var db = new AppDbContext(options, dispatcher);
        await db.Database.EnsureCreatedAsync();

        var org = new Organization { Name = "Resilient Org", Description = "d", Category = "Tech" };
        org.AddDomainEvent(new WaitlistPromotedDomainEvent(1, 1, "Evt"));
        db.Organizations.Add(org);

        await db.ExecuteInTransactionAsync(IsolationLevel.Serializable, async token =>
        {
            await db.SaveChangesAsync(token);
        });

        Assert.Single(dispatcher.Dispatched);
        db.ChangeTracker.Clear();
        Assert.True(await db.Organizations.AnyAsync(o => o.Name == "Resilient Org"));
    }

    [Fact]
    public async Task EventRegisteredEmailHandler_WhenEmailSenderThrows_CompletesWithoutThrowing()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var uni = new University { Name = "Resilient U", City = "Cairo", Country = "Egypt" };
        var fac = new Faculty { Name = "CS", Code = "CS", University = uni };
        db.Faculties.Add(fac);
        await db.SaveChangesAsync();

        var student = new Student
        {
            Email = "student@cu.edu.eg",
            PasswordHash = "hash",
            FirstName = "Salma",
            LastName = "Nour",
            AcademicYear = 2,
            FacultyId = fac.FacultyId,
            EmailNotificationsEnabled = true,
        };
        var org = new Organization { Name = "Resilient Org", Description = "d", Category = "Tech" };
        db.Students.Add(student);
        db.Organizations.Add(org);
        await db.SaveChangesAsync();

        var ev = new Event
        {
            Title = "Resilient Workshop",
            Description = "d",
            Type = EventType.Workshop,
            Location = "Hall A",
            StartDate = DateTime.UtcNow.AddDays(2),
            EndDate = DateTime.UtcNow.AddDays(2).AddHours(2),
            Capacity = 50,
            OrganizationId = org.OrganizationId,
        };
        db.Events.Add(ev);
        await db.SaveChangesAsync();

        var handler = new EventRegisteredEmailDomainEventHandler(
            db,
            new StubTemplateRenderer(),
            new ThrowingEmailSender(),
            logger: NullLogger<EventRegisteredEmailDomainEventHandler>.Instance);

        await handler.HandleAsync(new EventRegisteredDomainEvent(ev.EventId, student.StudentId, ev.Title, RegistrationStatus.Confirmed));
    }

    private sealed class StubTemplateRenderer : ITemplateRenderer
    {
        public Task<string> RenderEmailAsync(string templateFileName, IReadOnlyDictionary<string, string> values, CancellationToken ct = default)
            => Task.FromResult("<html><body>Event</body></html>");

        public Task<string> RenderEmailAsync(string templateFileName, IReadOnlyDictionary<string, string> scalarValues, IReadOnlyDictionary<string, SafeHtmlFragment>? rawFragments, CancellationToken ct = default)
            => Task.FromResult("<html><body>Event</body></html>");

        public IReadOnlyList<string> GetAvailableEmailTemplates() => [];

        public Task<string> RenderReportAsync(string templateFileName, IReadOnlyDictionary<string, string> encodedValues, CancellationToken ct = default)
            => Task.FromResult(string.Empty);
    }

    private sealed class ThrowingEmailSender : IEmailSender
    {
        public Task SendPasswordResetEmailAsync(string toEmail, string resetToken, CancellationToken ct = default)
            => throw new InvalidOperationException("SMTP host not configured");

        public Task SendEmailVerificationAsync(EmailVerificationMessage message, CancellationToken ct = default)
            => throw new InvalidOperationException("SMTP host not configured");

        public Task SendTemplatedEmailAsync(EmailDispatchRequest request, CancellationToken ct = default)
            => throw new InvalidOperationException("SMTP host not configured");
    }
}