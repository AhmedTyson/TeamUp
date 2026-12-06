// Date: 2026-11-26
// Purpose: Idempotent SQLite local-dev schema patcher keeping TeamUp.dev.db aligned with EF Core migrations (including Student nullable FacultyId, StoredImage nullable uploader, and ScoreTransaction AttendanceRevocation check constraint).

using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace TeamUp.Infrastructure.Persistence;

public static class SqliteDevSchemaPatcher
{
    #region Schema Patch Definitions & Entry Point

    private static readonly (string Table, string Column, string AlterSql)[] ColumnPatches =
    [
        ("University", "LogoUrl", "ALTER TABLE \"University\" ADD COLUMN \"LogoUrl\" TEXT NULL;"),
        ("Student", "FailedLoginCount", "ALTER TABLE \"Student\" ADD COLUMN \"FailedLoginCount\" INTEGER NOT NULL DEFAULT 0;"),
        ("Student", "LockoutEndUtc", "ALTER TABLE \"Student\" ADD COLUMN \"LockoutEndUtc\" TEXT NULL;"),
        ("Student", "PreviousRefreshToken", "ALTER TABLE \"Student\" ADD COLUMN \"PreviousRefreshToken\" TEXT NULL;"),
        ("Student", "PreviousRefreshTokenRotatedAt", "ALTER TABLE \"Student\" ADD COLUMN \"PreviousRefreshTokenRotatedAt\" TEXT NULL;"),
        ("ScoreTransaction", "SourceReferenceId", "ALTER TABLE \"ScoreTransaction\" ADD COLUMN \"SourceReferenceId\" INTEGER NULL;"),
        ("Student", "EmailNotificationsEnabled", "ALTER TABLE \"Student\" ADD COLUMN \"EmailNotificationsEnabled\" INTEGER NOT NULL DEFAULT 1;"),
        ("Student", "ReceiveLeaderboardDigests", "ALTER TABLE \"Student\" ADD COLUMN \"ReceiveLeaderboardDigests\" INTEGER NOT NULL DEFAULT 1;"),
        ("Student", "ReceiveProjectMatchEmails", "ALTER TABLE \"Student\" ADD COLUMN \"ReceiveProjectMatchEmails\" INTEGER NOT NULL DEFAULT 1;"),
        ("Student", "AffiliationType", "ALTER TABLE \"Student\" ADD COLUMN \"AffiliationType\" TEXT NOT NULL DEFAULT 'UniversityStudent';"),
        ("Student", "City", "ALTER TABLE \"Student\" ADD COLUMN \"City\" TEXT NULL;"),
        ("Student", "EmailVerifiedAtUtc", "ALTER TABLE \"Student\" ADD COLUMN \"EmailVerifiedAtUtc\" TEXT NULL;"),
        ("Student", "EmailVerificationToken", "ALTER TABLE \"Student\" ADD COLUMN \"EmailVerificationToken\" TEXT NULL;"),
        ("Student", "EmailVerificationTokenExpiresAt", "ALTER TABLE \"Student\" ADD COLUMN \"EmailVerificationTokenExpiresAt\" TEXT NULL;"),
        ("Organization", "Scope", "ALTER TABLE \"Organization\" ADD COLUMN \"Scope\" TEXT NOT NULL DEFAULT 'UniversityBranch';"),
        ("Organization", "UniversityId", "ALTER TABLE \"Organization\" ADD COLUMN \"UniversityId\" INTEGER NULL;"),
        ("Organization", "City", "ALTER TABLE \"Organization\" ADD COLUMN \"City\" TEXT NULL;"),
        ("Organization", "CoverImageUrl", "ALTER TABLE \"Organization\" ADD COLUMN \"CoverImageUrl\" TEXT NULL;"),
        ("Organization", "WebsiteUrl", "ALTER TABLE \"Organization\" ADD COLUMN \"WebsiteUrl\" TEXT NULL;"),
        ("Organization", "IsRecruiting", "ALTER TABLE \"Organization\" ADD COLUMN \"IsRecruiting\" INTEGER NOT NULL DEFAULT 0;"),
        ("Organization", "CurrentSeasonName", "ALTER TABLE \"Organization\" ADD COLUMN \"CurrentSeasonName\" TEXT NULL;"),
        ("OrganizationMember", "OrganizationUnitId", "ALTER TABLE \"OrganizationMember\" ADD COLUMN \"OrganizationUnitId\" INTEGER NULL;"),
        ("OrganizationMember", "HierarchyTier", "ALTER TABLE \"OrganizationMember\" ADD COLUMN \"HierarchyTier\" TEXT NOT NULL DEFAULT 'OrganizingCrew';"),
        ("MembershipApplication", "OrganizationUnitId", "ALTER TABLE \"MembershipApplication\" ADD COLUMN \"OrganizationUnitId\" INTEGER NULL;"),
        ("MembershipApplication", "SeasonName", "ALTER TABLE \"MembershipApplication\" ADD COLUMN \"SeasonName\" TEXT NULL;"),
        ("MembershipApplication", "Stage", "ALTER TABLE \"MembershipApplication\" ADD COLUMN \"Stage\" TEXT NOT NULL DEFAULT 'Applied';"),
        ("MembershipApplication", "ReviewerStudentId", "ALTER TABLE \"MembershipApplication\" ADD COLUMN \"ReviewerStudentId\" INTEGER NULL;"),
        ("MembershipApplication", "EvaluationScore", "ALTER TABLE \"MembershipApplication\" ADD COLUMN \"EvaluationScore\" REAL NULL;"),
        ("MembershipApplication", "InterviewNotes", "ALTER TABLE \"MembershipApplication\" ADD COLUMN \"InterviewNotes\" TEXT NULL;"),
        ("Event", "CoverImageUrl", "ALTER TABLE \"Event\" ADD COLUMN \"CoverImageUrl\" TEXT NULL;"),
        ("Project", "CoverImageUrl", "ALTER TABLE \"Project\" ADD COLUMN \"CoverImageUrl\" TEXT NULL;"),
        ("Event", "DeliveryMode", "ALTER TABLE \"Event\" ADD COLUMN \"DeliveryMode\" TEXT NOT NULL DEFAULT 'InPerson';"),
        ("Event", "IsPublic", "ALTER TABLE \"Event\" ADD COLUMN \"IsPublic\" INTEGER NOT NULL DEFAULT 1;"),
        ("Event", "MeetingUrl", "ALTER TABLE \"Event\" ADD COLUMN \"MeetingUrl\" TEXT NULL;"),
        ("Event", "OrganizationUnitId", "ALTER TABLE \"Event\" ADD COLUMN \"OrganizationUnitId\" INTEGER NULL;"),
        ("ProjectRequiredSkill", "RequiredYearsOfExperience", "ALTER TABLE \"ProjectRequiredSkill\" ADD COLUMN \"RequiredYearsOfExperience\" REAL NULL;"),
        ("Student", "TotalPoints", "ALTER TABLE \"Student\" ADD COLUMN \"TotalPoints\" INTEGER NOT NULL DEFAULT 0;"),
        ("ProjectInvitation", "ProposedRole", "ALTER TABLE \"ProjectInvitation\" ADD COLUMN \"ProposedRole\" TEXT NOT NULL DEFAULT 'Member';"),
        ("ProjectInvitation", "ExpiresAt", "ALTER TABLE \"ProjectInvitation\" ADD COLUMN \"ExpiresAt\" TEXT NULL;"),
    ];

    private static readonly string[] DdlCreateIfMissingStatements =
    [
        "CREATE UNIQUE INDEX IF NOT EXISTS IX_ScoreTransaction_StudentId_SourceType_SourceReferenceId ON ScoreTransaction (StudentId, SourceType, SourceReferenceId) WHERE SourceReferenceId IS NOT NULL;",
        "CREATE TABLE IF NOT EXISTS OrganizationUnit (OrganizationUnitId INTEGER PRIMARY KEY AUTOINCREMENT, OrganizationId INTEGER NOT NULL, Name TEXT NOT NULL, Code TEXT NOT NULL, Description TEXT NULL, UnitType TEXT NOT NULL DEFAULT 'TechnicalChapter', IsRecruiting INTEGER NOT NULL DEFAULT 0, OpenSeats INTEGER NULL, DeletedAt TEXT NULL, FOREIGN KEY (OrganizationId) REFERENCES Organization (OrganizationId));",
        "CREATE UNIQUE INDEX IF NOT EXISTS IX_OrganizationUnit_OrganizationId_Code ON OrganizationUnit (OrganizationId, Code) WHERE DeletedAt IS NULL;",
        "CREATE TABLE IF NOT EXISTS StoredImage (StoredImageId TEXT NOT NULL CONSTRAINT PK_StoredImage PRIMARY KEY, UploadedByStudentId INTEGER NULL, Content BLOB NOT NULL, ContentType TEXT NOT NULL, SizeBytes INTEGER NOT NULL, UploadedAt TEXT NOT NULL, FOREIGN KEY (UploadedByStudentId) REFERENCES Student (StudentId) ON DELETE RESTRICT);",
        "CREATE INDEX IF NOT EXISTS IX_StoredImage_UploadedByStudentId ON StoredImage (UploadedByStudentId);",
        "CREATE TABLE IF NOT EXISTS OrganizationCreationRequest (RequestId INTEGER PRIMARY KEY AUTOINCREMENT, RequesterStudentId INTEGER NOT NULL, Name TEXT NOT NULL, Description TEXT NOT NULL, Category TEXT NOT NULL, Scope TEXT NOT NULL DEFAULT 'UniversityBranch', UniversityId INTEGER NULL, City TEXT NULL, LogoUrl TEXT NULL, CoverImageUrl TEXT NULL, WebsiteUrl TEXT NULL, CurrentSeasonName TEXT NULL, Justification TEXT NULL, Status TEXT NOT NULL DEFAULT 'Pending', RequestedAt TEXT NOT NULL DEFAULT (datetime('now')), ReviewedAt TEXT NULL, ReviewedByStudentId INTEGER NULL, ReviewNotes TEXT NULL, CreatedOrganizationId INTEGER NULL, DeletedAt TEXT NULL, FOREIGN KEY (RequesterStudentId) REFERENCES Student (StudentId), FOREIGN KEY (UniversityId) REFERENCES University (UniversityId), FOREIGN KEY (ReviewedByStudentId) REFERENCES Student (StudentId), FOREIGN KEY (CreatedOrganizationId) REFERENCES Organization (OrganizationId));",
        "CREATE UNIQUE INDEX IF NOT EXISTS IX_OrganizationCreationRequest_RequesterStudentId_Name ON OrganizationCreationRequest (RequesterStudentId, Name) WHERE DeletedAt IS NULL AND Status = 'Pending';",
        "CREATE INDEX IF NOT EXISTS IX_OrganizationCreationRequest_Status_RequestedAt ON OrganizationCreationRequest (Status, RequestedAt) WHERE DeletedAt IS NULL;",
        "CREATE INDEX IF NOT EXISTS IX_OrganizationCreationRequest_RequesterStudentId ON OrganizationCreationRequest (RequesterStudentId);",
        "CREATE TABLE IF NOT EXISTS ProjectInvitation (InvitationId INTEGER PRIMARY KEY AUTOINCREMENT, ProjectId INTEGER NOT NULL, StudentId INTEGER NOT NULL, SenderId INTEGER NOT NULL, ProposedRole TEXT NOT NULL DEFAULT 'Member', Message TEXT NULL, Status TEXT NOT NULL DEFAULT 'Pending', CreatedAt TEXT NOT NULL DEFAULT (datetime('now')), ExpiresAt TEXT NULL, RespondedAt TEXT NULL, DeletedAt TEXT NULL, CONSTRAINT CK_ProjectInvitation_Status CHECK ([Status] IN ('Pending', 'Accepted', 'Rejected', 'Cancelled')), FOREIGN KEY (ProjectId) REFERENCES Project (ProjectId) ON DELETE RESTRICT, FOREIGN KEY (StudentId) REFERENCES Student (StudentId) ON DELETE RESTRICT, FOREIGN KEY (SenderId) REFERENCES Student (StudentId) ON DELETE RESTRICT);",
        "CREATE UNIQUE INDEX IF NOT EXISTS IX_ProjectInvitation_ProjectId_StudentId ON ProjectInvitation (ProjectId, StudentId) WHERE [DeletedAt] IS NULL AND [Status] = 'Pending';",
        "CREATE INDEX IF NOT EXISTS IX_ProjectInvitation_SenderId ON ProjectInvitation (SenderId);",
        "CREATE INDEX IF NOT EXISTS IX_ProjectInvitation_StudentId_Status_CreatedAt_InvitationId ON ProjectInvitation (StudentId, Status, CreatedAt, InvitationId);",
        "CREATE INDEX IF NOT EXISTS IX_ProjectInvitation_ProjectId_Status_CreatedAt_InvitationId ON ProjectInvitation (ProjectId, Status, CreatedAt, InvitationId);",
        "CREATE INDEX IF NOT EXISTS IX_Student_TotalPoints_StudentId ON Student (TotalPoints DESC, StudentId ASC) WHERE [DeletedAt] IS NULL;",
        "CREATE INDEX IF NOT EXISTS IX_Student_FirstName_LastName_StudentId ON Student (FirstName, LastName, StudentId) WHERE [DeletedAt] IS NULL;",
        "CREATE INDEX IF NOT EXISTS IX_Student_Role_StudentId ON Student (Role, StudentId) WHERE [DeletedAt] IS NULL;",
        "CREATE INDEX IF NOT EXISTS IX_Student_RefreshToken ON Student (RefreshToken) WHERE [RefreshToken] IS NOT NULL;",
        "CREATE INDEX IF NOT EXISTS IX_Student_PreviousRefreshToken ON Student (PreviousRefreshToken) WHERE [PreviousRefreshToken] IS NOT NULL;",
        "CREATE INDEX IF NOT EXISTS IX_AuditLog_OccurredAt_AuditLogId ON AuditLog (OccurredAt DESC, AuditLogId DESC);",
        "CREATE INDEX IF NOT EXISTS IX_AuditLog_Action_OccurredAt_AuditLogId ON AuditLog (Action, OccurredAt DESC, AuditLogId DESC);",
        "CREATE INDEX IF NOT EXISTS IX_Project_Status_CreatedAt_ProjectId ON Project (Status, CreatedAt DESC, ProjectId DESC) WHERE [DeletedAt] IS NULL;",
        "CREATE INDEX IF NOT EXISTS IX_Project_CreatedAt_ProjectId ON Project (CreatedAt DESC, ProjectId DESC) WHERE [DeletedAt] IS NULL;",
        "CREATE INDEX IF NOT EXISTS IX_ScoreTransaction_StudentId_CreatedAt_TransactionId ON ScoreTransaction (StudentId, CreatedAt DESC, TransactionId DESC);",
        "CREATE UNIQUE INDEX IF NOT EXISTS IX_ScoreTransaction_TaskCompleted_Once ON ScoreTransaction (SourceType, SourceReferenceId) WHERE [SourceType] = 'TaskCompleted' AND [SourceReferenceId] IS NOT NULL;",
        "CREATE INDEX IF NOT EXISTS IX_Notification_StudentId_IsRead_CreatedAt_NotificationId ON Notification (StudentId, IsRead, CreatedAt DESC, NotificationId DESC);",
        "CREATE INDEX IF NOT EXISTS IX_Event_StartDate_EventId ON Event (StartDate, EventId) WHERE [DeletedAt] IS NULL;",
        "CREATE INDEX IF NOT EXISTS IX_Event_IsPublic_StartDate_EventId ON Event (IsPublic, StartDate, EventId) WHERE [DeletedAt] IS NULL;"
    ];

    public static async Task PatchAsync(AppDbContext db, CancellationToken ct = default)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
            await conn.OpenAsync(ct);

        foreach (var (table, column, alterSql) in ColumnPatches)
        {
            if (await TableExistsAsync(conn, table, ct) && !await ColumnExistsAsync(conn, table, column, ct))
            {
                try
                {
                    await db.Database.ExecuteSqlRawAsync(alterSql, ct);
                }
                catch (SqliteException ex) when (ex.Message.Contains("duplicate column name", StringComparison.OrdinalIgnoreCase))
                {
                    // Safe race guard if column already exists.
                }
            }
        }

        foreach (var sql in DdlCreateIfMissingStatements)
        {
            try
            {
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            }
            catch (SqliteException ex) when (
                sql.StartsWith("CREATE ", StringComparison.OrdinalIgnoreCase)
                && sql.Contains(" INDEX ", StringComparison.OrdinalIgnoreCase)
                && ex.Message.Contains("no such table", StringComparison.OrdinalIgnoreCase))
            {
                // Skip optional keyset index creation on minimal partial legacy SQLite fixtures missing unrelated tables.
            }
        }

        await RebuildStudentIfFacultyNotNullAsync(conn, ct);
        await RebuildStoredImageIfUploaderNotNullAsync(conn, ct);
        await RebuildScoreTransactionIfMissingAttendanceRevocationAsync(conn, ct);
        await RebuildStudentSkillIfMissingSixLevelsAsync(conn, ct);
        await RebuildProjectRequiredSkillIfMissingSixLevelsAsync(conn, ct);
        await RebuildNotificationIfMissingProjectInvitationAsync(conn, ct);

        // Keep denormalized Student.TotalPoints reconciled on upgraded local SQLite dev databases.
        if (await TableExistsAsync(conn, "Student", ct) && await TableExistsAsync(conn, "ScoreTransaction", ct))
        {
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE \"Student\" SET \"TotalPoints\" = COALESCE((SELECT SUM(\"Points\") FROM \"ScoreTransaction\" WHERE \"ScoreTransaction\".\"StudentId\" = \"Student\".\"StudentId\"), 0);",
                ct);
        }
    }

    #endregion

    #region Schema Probes

    private static readonly HashSet<string> AllowedPatchTables =
        ColumnPatches.Select(p => p.Table).ToHashSet(StringComparer.Ordinal);

    private static async Task<bool> TableExistsAsync(DbConnection conn, string table, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        var p = cmd.CreateParameter();
        p.ParameterName = "$name";
        p.Value = table;
        cmd.Parameters.Add(p);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct) ?? 0) > 0;
    }

    private static async Task<bool> ColumnExistsAsync(DbConnection conn, string table, string column, CancellationToken ct)
    {
        if (!AllowedPatchTables.Contains(table))
            throw new ArgumentException($"Unsupported SQLite schema patch table '{table}'.", nameof(table));

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $col;";
        var p = cmd.CreateParameter();
        p.ParameterName = "$col";
        p.Value = column;
        cmd.Parameters.Add(p);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct) ?? 0) > 0;
    }

    #endregion

    #region Table Rebuild Migrations

    private static async Task RebuildStudentIfFacultyNotNullAsync(DbConnection conn, CancellationToken ct)
    {
        await using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT \"notnull\" FROM pragma_table_info('Student') WHERE name = 'FacultyId';";
        var facultyNotNull = Convert.ToInt32(await checkCmd.ExecuteScalarAsync(ct) ?? 0) == 1;
        if (!facultyNotNull)
            return;

        await ExecuteTableRebuildAsync(conn, """
            ALTER TABLE "Student" RENAME TO "_Student_legacy";
            CREATE TABLE "Student" (
                "StudentId" INTEGER NOT NULL CONSTRAINT "PK_Student" PRIMARY KEY AUTOINCREMENT,
                "Email" TEXT NOT NULL,
                "PasswordHash" TEXT NOT NULL,
                "FirstName" TEXT NOT NULL,
                "LastName" TEXT NOT NULL,
                "AcademicYear" INTEGER NOT NULL,
                "Role" TEXT NOT NULL DEFAULT 'Student',
                "SecurityStamp" TEXT NOT NULL,
                "ShowEmailInDirectory" INTEGER NOT NULL DEFAULT 0,
                "FacultyId" INTEGER NULL,
                "RefreshToken" TEXT NULL,
                "RefreshTokenExpiresAt" TEXT NULL,
                "PasswordResetToken" TEXT NULL,
                "PasswordResetTokenExpiresAt" TEXT NULL,
                "EmailVerifiedAtUtc" TEXT NULL,
                "EmailVerificationToken" TEXT NULL,
                "EmailVerificationTokenExpiresAt" TEXT NULL,
                "DeletedAt" TEXT NULL,
                "FailedLoginCount" INTEGER NOT NULL DEFAULT 0,
                "LockoutEndUtc" TEXT NULL,
                "PreviousRefreshToken" TEXT NULL,
                "PreviousRefreshTokenRotatedAt" TEXT NULL,
                "EmailNotificationsEnabled" INTEGER NOT NULL DEFAULT 1,
                "ReceiveLeaderboardDigests" INTEGER NOT NULL DEFAULT 1,
                "ReceiveProjectMatchEmails" INTEGER NOT NULL DEFAULT 1,
                "AffiliationType" TEXT NOT NULL DEFAULT 'UniversityStudent',
                "City" TEXT NULL,
                "TotalPoints" INTEGER NOT NULL DEFAULT 0,
                CONSTRAINT "CK_Student_AcademicYear" CHECK ([AcademicYear] BETWEEN 1 AND 7),
                CONSTRAINT "CK_Student_Role" CHECK ([Role] IN ('Student', 'OrgAdmin', 'PlatformAdmin')),
                CONSTRAINT "FK_Student_Faculty_FacultyId" FOREIGN KEY ("FacultyId") REFERENCES "Faculty" ("FacultyId") ON DELETE RESTRICT
            );
            INSERT INTO "Student" (
                "StudentId", "Email", "PasswordHash", "FirstName", "LastName", "AcademicYear", "Role",
                "SecurityStamp", "ShowEmailInDirectory", "FacultyId", "RefreshToken", "RefreshTokenExpiresAt",
                "PasswordResetToken", "PasswordResetTokenExpiresAt", "EmailVerifiedAtUtc",
                "EmailVerificationToken", "EmailVerificationTokenExpiresAt", "DeletedAt", "FailedLoginCount",
                "LockoutEndUtc", "PreviousRefreshToken", "PreviousRefreshTokenRotatedAt",
                "EmailNotificationsEnabled", "ReceiveLeaderboardDigests", "ReceiveProjectMatchEmails",
                "AffiliationType", "City"
            )
            SELECT
                "StudentId", "Email", "PasswordHash", "FirstName", "LastName", "AcademicYear", "Role",
                "SecurityStamp", "ShowEmailInDirectory", "FacultyId", "RefreshToken", "RefreshTokenExpiresAt",
                "PasswordResetToken", "PasswordResetTokenExpiresAt", "EmailVerifiedAtUtc",
                "EmailVerificationToken", "EmailVerificationTokenExpiresAt", "DeletedAt", "FailedLoginCount",
                "LockoutEndUtc", "PreviousRefreshToken", "PreviousRefreshTokenRotatedAt",
                "EmailNotificationsEnabled", "ReceiveLeaderboardDigests", "ReceiveProjectMatchEmails",
                "AffiliationType", "City"
            FROM "_Student_legacy";
            DROP TABLE "_Student_legacy";
            CREATE UNIQUE INDEX "IX_Student_Email" ON "Student" ("Email") WHERE [DeletedAt] IS NULL;
            CREATE INDEX "IX_Student_FacultyId" ON "Student" ("FacultyId");
            """, ct);
    }

    private static async Task RebuildStoredImageIfUploaderNotNullAsync(DbConnection conn, CancellationToken ct)
    {
        await using var imageCheckCmd = conn.CreateCommand();
        imageCheckCmd.CommandText = "SELECT \"notnull\" FROM pragma_table_info('StoredImage') WHERE name = 'UploadedByStudentId';";
        var uploaderNotNull = Convert.ToInt32(await imageCheckCmd.ExecuteScalarAsync(ct) ?? 0) == 1;
        if (!uploaderNotNull)
            return;

        await ExecuteTableRebuildAsync(conn, """
            ALTER TABLE "StoredImage" RENAME TO "_StoredImage_legacy";
            CREATE TABLE "StoredImage" (
                "StoredImageId" TEXT NOT NULL CONSTRAINT "PK_StoredImage" PRIMARY KEY,
                "UploadedByStudentId" INTEGER NULL,
                "Content" BLOB NOT NULL,
                "ContentType" TEXT NOT NULL,
                "SizeBytes" INTEGER NOT NULL,
                "UploadedAt" TEXT NOT NULL,
                CONSTRAINT "FK_StoredImage_Student_UploadedByStudentId" FOREIGN KEY ("UploadedByStudentId") REFERENCES "Student" ("StudentId") ON DELETE RESTRICT
            );
            INSERT INTO "StoredImage" ("StoredImageId", "UploadedByStudentId", "Content", "ContentType", "SizeBytes", "UploadedAt")
            SELECT "StoredImageId", "UploadedByStudentId", "Content", "ContentType", "SizeBytes", "UploadedAt"
            FROM "_StoredImage_legacy";
            DROP TABLE "_StoredImage_legacy";
            CREATE INDEX "IX_StoredImage_UploadedByStudentId" ON "StoredImage" ("UploadedByStudentId");
            """, ct);
    }

    private static async Task RebuildScoreTransactionIfMissingAttendanceRevocationAsync(DbConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'ScoreTransaction';";
        var createSql = (await cmd.ExecuteScalarAsync(ct)) as string;
        if (string.IsNullOrWhiteSpace(createSql) ||
            createSql.Contains("AttendanceRevocation", StringComparison.Ordinal))
        {
            return;
        }

        await ExecuteTableRebuildAsync(conn, """
            ALTER TABLE "ScoreTransaction" RENAME TO "_ScoreTransaction_legacy";
            CREATE TABLE "ScoreTransaction" (
                "TransactionId" INTEGER NOT NULL CONSTRAINT "PK_ScoreTransaction" PRIMARY KEY AUTOINCREMENT,
                "StudentId" INTEGER NOT NULL,
                "Points" INTEGER NOT NULL,
                "Reason" TEXT NOT NULL,
                "SourceType" TEXT NOT NULL,
                "SourceReferenceId" INTEGER NULL,
                "CreatedAt" TEXT NOT NULL,
                CONSTRAINT "CK_ScoreTransaction_SourceType" CHECK ([SourceType] IN ('EventAttendance', 'TaskCompleted', 'ProjectDelivered', 'Manual', 'AttendanceRevocation')),
                CONSTRAINT "FK_ScoreTransaction_Student_StudentId" FOREIGN KEY ("StudentId") REFERENCES "Student" ("StudentId") ON DELETE RESTRICT
            );
            INSERT INTO "ScoreTransaction" ("TransactionId", "StudentId", "Points", "Reason", "SourceType", "SourceReferenceId", "CreatedAt")
            SELECT "TransactionId", "StudentId", "Points", "Reason", "SourceType", "SourceReferenceId", "CreatedAt"
            FROM "_ScoreTransaction_legacy";
            DROP TABLE "_ScoreTransaction_legacy";
            CREATE INDEX "IX_ScoreTransaction_StudentId_CreatedAt" ON "ScoreTransaction" ("StudentId", "CreatedAt");
            CREATE UNIQUE INDEX "IX_ScoreTransaction_StudentId_SourceType_SourceReferenceId" ON "ScoreTransaction" ("StudentId", "SourceType", "SourceReferenceId") WHERE SourceReferenceId IS NOT NULL;
            """, ct);
    }

    private static async Task RebuildStudentSkillIfMissingSixLevelsAsync(DbConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'StudentSkill';";
        var createSql = (await cmd.ExecuteScalarAsync(ct)) as string;
        if (string.IsNullOrWhiteSpace(createSql) ||
            createSql.Contains("Expert", StringComparison.Ordinal))
        {
            return;
        }

        await ExecuteTableRebuildAsync(conn, """
            ALTER TABLE "StudentSkill" RENAME TO "_StudentSkill_legacy";
            CREATE TABLE "StudentSkill" (
                "StudentId" INTEGER NOT NULL,
                "SkillId" INTEGER NOT NULL,
                "ProficiencyLevel" TEXT NOT NULL,
                "YearsOfExperience" decimal(3,1) NOT NULL DEFAULT 0.0,
                "DeletedAt" TEXT NULL,
                CONSTRAINT "PK_StudentSkill" PRIMARY KEY ("StudentId", "SkillId"),
                CONSTRAINT "CK_StudentSkill_ProficiencyLevel" CHECK ([ProficiencyLevel] IN ('Beginner', 'Elementary', 'Intermediate', 'Proficient', 'Advanced', 'Expert')),
                CONSTRAINT "CK_StudentSkill_Years" CHECK ([YearsOfExperience] >= 0),
                CONSTRAINT "FK_StudentSkill_Skill_SkillId" FOREIGN KEY ("SkillId") REFERENCES "Skill" ("SkillId") ON DELETE RESTRICT,
                CONSTRAINT "FK_StudentSkill_Student_StudentId" FOREIGN KEY ("StudentId") REFERENCES "Student" ("StudentId") ON DELETE RESTRICT
            );
            INSERT INTO "StudentSkill" ("StudentId", "SkillId", "ProficiencyLevel", "YearsOfExperience", "DeletedAt")
            SELECT "StudentId", "SkillId", "ProficiencyLevel", "YearsOfExperience", "DeletedAt"
            FROM "_StudentSkill_legacy";
            DROP TABLE "_StudentSkill_legacy";
            CREATE INDEX "IX_StudentSkill_SkillId" ON "StudentSkill" ("SkillId");
            """, ct);
    }

    private static async Task RebuildProjectRequiredSkillIfMissingSixLevelsAsync(DbConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'ProjectRequiredSkill';";
        var createSql = (await cmd.ExecuteScalarAsync(ct)) as string;
        if (string.IsNullOrWhiteSpace(createSql) ||
            (createSql.Contains("Expert", StringComparison.Ordinal) &&
             createSql.Contains("CK_ProjectRequiredSkill_RequiredYears", StringComparison.Ordinal)))
        {
            return;
        }

        await ExecuteTableRebuildAsync(conn, """
            ALTER TABLE "ProjectRequiredSkill" RENAME TO "_ProjectRequiredSkill_legacy";
            CREATE TABLE "ProjectRequiredSkill" (
                "ProjectId" INTEGER NOT NULL,
                "SkillId" INTEGER NOT NULL,
                "RequiredLevel" TEXT NOT NULL,
                "IsMandatory" INTEGER NOT NULL,
                "RequiredYearsOfExperience" decimal(3,1) NULL,
                "DeletedAt" TEXT NULL,
                CONSTRAINT "PK_ProjectRequiredSkill" PRIMARY KEY ("ProjectId", "SkillId"),
                CONSTRAINT "CK_ProjectRequiredSkill_RequiredLevel" CHECK ([RequiredLevel] IN ('Beginner', 'Elementary', 'Intermediate', 'Proficient', 'Advanced', 'Expert')),
                CONSTRAINT "CK_ProjectRequiredSkill_RequiredYears" CHECK ([RequiredYearsOfExperience] IS NULL OR [RequiredYearsOfExperience] >= 0),
                CONSTRAINT "FK_ProjectRequiredSkill_Project_ProjectId" FOREIGN KEY ("ProjectId") REFERENCES "Project" ("ProjectId") ON DELETE RESTRICT,
                CONSTRAINT "FK_ProjectRequiredSkill_Skill_SkillId" FOREIGN KEY ("SkillId") REFERENCES "Skill" ("SkillId") ON DELETE RESTRICT
            );
            INSERT INTO "ProjectRequiredSkill" ("ProjectId", "SkillId", "RequiredLevel", "IsMandatory", "RequiredYearsOfExperience", "DeletedAt")
            SELECT "ProjectId", "SkillId", "RequiredLevel", "IsMandatory", "RequiredYearsOfExperience", "DeletedAt"
            FROM "_ProjectRequiredSkill_legacy";
            DROP TABLE "_ProjectRequiredSkill_legacy";
            CREATE INDEX "IX_ProjectRequiredSkill_SkillId" ON "ProjectRequiredSkill" ("SkillId");
            """, ct);
    }

    private static async Task RebuildNotificationIfMissingProjectInvitationAsync(DbConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'Notification';";
        var createSql = (await cmd.ExecuteScalarAsync(ct)) as string;
        if (string.IsNullOrWhiteSpace(createSql) ||
            createSql.Contains("ProjectInvitation", StringComparison.Ordinal))
        {
            return;
        }

        await ExecuteTableRebuildAsync(conn, """
            ALTER TABLE "Notification" RENAME TO "_Notification_legacy";
            CREATE TABLE "Notification" (
                "NotificationId" INTEGER NOT NULL CONSTRAINT "PK_Notification" PRIMARY KEY AUTOINCREMENT,
                "StudentId" INTEGER NOT NULL,
                "Title" TEXT NOT NULL,
                "Message" TEXT NOT NULL,
                "Type" TEXT NOT NULL,
                "IsRead" INTEGER NOT NULL DEFAULT 0,
                "CreatedAt" TEXT NOT NULL DEFAULT (datetime('now')),
                "DeletedAt" TEXT NULL,
                CONSTRAINT "CK_Notification_Type" CHECK ([Type] IN ('ApplicationStatus', 'TaskAssigned', 'BadgeEarned', 'EventReminder', 'ProjectInvitation')),
                CONSTRAINT "FK_Notification_Student_StudentId" FOREIGN KEY ("StudentId") REFERENCES "Student" ("StudentId") ON DELETE RESTRICT
            );
            INSERT INTO "Notification" ("NotificationId", "StudentId", "Title", "Message", "Type", "IsRead", "CreatedAt", "DeletedAt")
            SELECT "NotificationId", "StudentId", "Title", "Message", "Type", "IsRead", "CreatedAt", "DeletedAt"
            FROM "_Notification_legacy";
            DROP TABLE "_Notification_legacy";
            CREATE INDEX "IX_Notification_StudentId_IsRead_CreatedAt" ON "Notification" ("StudentId", "IsRead", "CreatedAt");
            """, ct);
    }

    private static async Task ExecuteTableRebuildAsync(DbConnection conn, string sql, CancellationToken ct)
    {
        await using var pragmaOff = conn.CreateCommand();
        pragmaOff.CommandText = "PRAGMA foreign_keys = OFF; PRAGMA legacy_alter_table = ON;";
        await pragmaOff.ExecuteNonQueryAsync(ct);
        try
        {
            await using var tx = await conn.BeginTransactionAsync(ct);
            await using var rebuildCmd = conn.CreateCommand();
            rebuildCmd.Transaction = tx;
            rebuildCmd.CommandText = sql;
            await rebuildCmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
        }
        finally
        {
            await using var pragmaOn = conn.CreateCommand();
            pragmaOn.CommandText = "PRAGMA legacy_alter_table = OFF; PRAGMA foreign_keys = ON;";
            await pragmaOn.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }

    #endregion
}
