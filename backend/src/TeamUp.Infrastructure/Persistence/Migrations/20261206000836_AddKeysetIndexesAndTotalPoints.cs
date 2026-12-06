using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeamUp.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261206000836_AddKeysetIndexesAndTotalPoints : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ScoreTransaction_StudentId_CreatedAt",
            table: "ScoreTransaction");

        migrationBuilder.DropIndex(
            name: "IX_ProjectTask_ProjectId",
            table: "ProjectTask");

        migrationBuilder.DropIndex(
            name: "IX_OrganizationCreationRequest_RequesterStudentId",
            table: "OrganizationCreationRequest");

        migrationBuilder.DropIndex(
            name: "IX_OrganizationCreationRequest_Status_RequestedAt",
            table: "OrganizationCreationRequest");

        migrationBuilder.DropIndex(
            name: "IX_Notification_StudentId_IsRead_CreatedAt",
            table: "Notification");

        migrationBuilder.DropIndex(
            name: "IX_EventRegistration_StudentId",
            table: "EventRegistration");

        migrationBuilder.DropIndex(
            name: "IX_Event_StartDate_Title",
            table: "Event");

        migrationBuilder.DropIndex(
            name: "IX_AuditLog_ActorStudentId",
            table: "AuditLog");

        migrationBuilder.DropIndex(
            name: "IX_AuditLog_EntityType_EntityId",
            table: "AuditLog");

        migrationBuilder.DropIndex(
            name: "IX_AuditLog_OccurredAt",
            table: "AuditLog");

        migrationBuilder.AddColumn<long>(
            name: "TotalPoints",
            table: "Student",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        // Backfill existing students' cached XP balances from the immutable ScoreTransaction ledger.
        migrationBuilder.Sql(
            "UPDATE [Student] SET [TotalPoints] = COALESCE((SELECT SUM(CAST([Points] AS bigint)) FROM [ScoreTransaction] WHERE [ScoreTransaction].[StudentId] = [Student].[StudentId]), 0);");

        migrationBuilder.CreateIndex(
            name: "IX_University_Name_UniversityId",
            table: "University",
            columns: new[] { "Name", "UniversityId" },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Student_FirstName_LastName_StudentId",
            table: "Student",
            columns: new[] { "FirstName", "LastName", "StudentId" },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Student_PreviousRefreshToken",
            table: "Student",
            column: "PreviousRefreshToken",
            filter: "[PreviousRefreshToken] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Student_RefreshToken",
            table: "Student",
            column: "RefreshToken",
            filter: "[RefreshToken] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Student_Role_StudentId",
            table: "Student",
            columns: new[] { "Role", "StudentId" },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Student_TotalPoints_StudentId",
            table: "Student",
            columns: new[] { "TotalPoints", "StudentId" },
            descending: new[] { true, false },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Skill_Category_Name",
            table: "Skill",
            columns: new[] { "Category", "Name" },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ScoreTransaction_StudentId_CreatedAt_TransactionId",
            table: "ScoreTransaction",
            columns: new[] { "StudentId", "CreatedAt", "TransactionId" },
            descending: new[] { false, true, true });

        migrationBuilder.CreateIndex(
            name: "IX_ScoreTransaction_TaskCompleted_Once",
            table: "ScoreTransaction",
            columns: new[] { "SourceType", "SourceReferenceId" },
            unique: true,
            filter: "[SourceType] = 'TaskCompleted' AND [SourceReferenceId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectTask_ProjectId_Status_TaskId",
            table: "ProjectTask",
            columns: new[] { "ProjectId", "Status", "TaskId" },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectApplication_ProjectId_Status_AppliedAt_ApplicationId",
            table: "ProjectApplication",
            columns: new[] { "ProjectId", "Status", "AppliedAt", "ApplicationId" },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Project_CreatedAt_ProjectId",
            table: "Project",
            columns: new[] { "CreatedAt", "ProjectId" },
            descending: Array.Empty<bool>(),
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Project_Status_CreatedAt_ProjectId",
            table: "Project",
            columns: new[] { "Status", "CreatedAt", "ProjectId" },
            descending: new[] { false, true, true },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OrganizationCreationRequest_RequesterStudentId_RequestedAt_RequestId",
            table: "OrganizationCreationRequest",
            columns: new[] { "RequesterStudentId", "RequestedAt", "RequestId" },
            descending: new[] { false, true, true },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_OrganizationCreationRequest_Status_RequestedAt_RequestId",
            table: "OrganizationCreationRequest",
            columns: new[] { "Status", "RequestedAt", "RequestId" },
            descending: new[] { false, true, true },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Notification_StudentId_CreatedAt_NotificationId",
            table: "Notification",
            columns: new[] { "StudentId", "CreatedAt", "NotificationId" },
            descending: new[] { false, true, true });

        migrationBuilder.CreateIndex(
            name: "IX_Notification_StudentId_IsRead_CreatedAt_NotificationId",
            table: "Notification",
            columns: new[] { "StudentId", "IsRead", "CreatedAt", "NotificationId" },
            descending: new[] { false, false, true, true });

        migrationBuilder.CreateIndex(
            name: "IX_Faculty_UniversityId_Name",
            table: "Faculty",
            columns: new[] { "UniversityId", "Name" },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_EventRegistration_StudentId_RegisteredAt_EventId",
            table: "EventRegistration",
            columns: new[] { "StudentId", "RegisteredAt", "EventId" });

        migrationBuilder.CreateIndex(
            name: "IX_Event_IsPublic_StartDate_EventId",
            table: "Event",
            columns: new[] { "IsPublic", "StartDate", "EventId" },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Event_StartDate_EventId",
            table: "Event",
            columns: new[] { "StartDate", "EventId" },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_AuditLog_Action_OccurredAt_AuditLogId",
            table: "AuditLog",
            columns: new[] { "Action", "OccurredAt", "AuditLogId" },
            descending: new[] { false, true, true });

        migrationBuilder.CreateIndex(
            name: "IX_AuditLog_ActorStudentId_OccurredAt",
            table: "AuditLog",
            columns: new[] { "ActorStudentId", "OccurredAt" });

        migrationBuilder.CreateIndex(
            name: "IX_AuditLog_EntityType_EntityId_OccurredAt",
            table: "AuditLog",
            columns: new[] { "EntityType", "EntityId", "OccurredAt" });

        migrationBuilder.CreateIndex(
            name: "IX_AuditLog_OccurredAt_AuditLogId",
            table: "AuditLog",
            columns: new[] { "OccurredAt", "AuditLogId" },
            descending: Array.Empty<bool>());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_University_Name_UniversityId",
            table: "University");

        migrationBuilder.DropIndex(
            name: "IX_Student_FirstName_LastName_StudentId",
            table: "Student");

        migrationBuilder.DropIndex(
            name: "IX_Student_PreviousRefreshToken",
            table: "Student");

        migrationBuilder.DropIndex(
            name: "IX_Student_RefreshToken",
            table: "Student");

        migrationBuilder.DropIndex(
            name: "IX_Student_Role_StudentId",
            table: "Student");

        migrationBuilder.DropIndex(
            name: "IX_Student_TotalPoints_StudentId",
            table: "Student");

        migrationBuilder.DropIndex(
            name: "IX_Skill_Category_Name",
            table: "Skill");

        migrationBuilder.DropIndex(
            name: "IX_ScoreTransaction_StudentId_CreatedAt_TransactionId",
            table: "ScoreTransaction");

        migrationBuilder.DropIndex(
            name: "IX_ScoreTransaction_TaskCompleted_Once",
            table: "ScoreTransaction");

        migrationBuilder.DropIndex(
            name: "IX_ProjectTask_ProjectId_Status_TaskId",
            table: "ProjectTask");

        migrationBuilder.DropIndex(
            name: "IX_ProjectApplication_ProjectId_Status_AppliedAt_ApplicationId",
            table: "ProjectApplication");

        migrationBuilder.DropIndex(
            name: "IX_Project_CreatedAt_ProjectId",
            table: "Project");

        migrationBuilder.DropIndex(
            name: "IX_Project_Status_CreatedAt_ProjectId",
            table: "Project");

        migrationBuilder.DropIndex(
            name: "IX_OrganizationCreationRequest_RequesterStudentId_RequestedAt_RequestId",
            table: "OrganizationCreationRequest");

        migrationBuilder.DropIndex(
            name: "IX_OrganizationCreationRequest_Status_RequestedAt_RequestId",
            table: "OrganizationCreationRequest");

        migrationBuilder.DropIndex(
            name: "IX_Notification_StudentId_CreatedAt_NotificationId",
            table: "Notification");

        migrationBuilder.DropIndex(
            name: "IX_Notification_StudentId_IsRead_CreatedAt_NotificationId",
            table: "Notification");

        migrationBuilder.DropIndex(
            name: "IX_Faculty_UniversityId_Name",
            table: "Faculty");

        migrationBuilder.DropIndex(
            name: "IX_EventRegistration_StudentId_RegisteredAt_EventId",
            table: "EventRegistration");

        migrationBuilder.DropIndex(
            name: "IX_Event_IsPublic_StartDate_EventId",
            table: "Event");

        migrationBuilder.DropIndex(
            name: "IX_Event_StartDate_EventId",
            table: "Event");

        migrationBuilder.DropIndex(
            name: "IX_AuditLog_Action_OccurredAt_AuditLogId",
            table: "AuditLog");

        migrationBuilder.DropIndex(
            name: "IX_AuditLog_ActorStudentId_OccurredAt",
            table: "AuditLog");

        migrationBuilder.DropIndex(
            name: "IX_AuditLog_EntityType_EntityId_OccurredAt",
            table: "AuditLog");

        migrationBuilder.DropIndex(
            name: "IX_AuditLog_OccurredAt_AuditLogId",
            table: "AuditLog");

        migrationBuilder.DropColumn(
            name: "TotalPoints",
            table: "Student");

        migrationBuilder.CreateIndex(
            name: "IX_ScoreTransaction_StudentId_CreatedAt",
            table: "ScoreTransaction",
            columns: new[] { "StudentId", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_ProjectTask_ProjectId",
            table: "ProjectTask",
            column: "ProjectId");

        migrationBuilder.CreateIndex(
            name: "IX_OrganizationCreationRequest_RequesterStudentId",
            table: "OrganizationCreationRequest",
            column: "RequesterStudentId");

        migrationBuilder.CreateIndex(
            name: "IX_OrganizationCreationRequest_Status_RequestedAt",
            table: "OrganizationCreationRequest",
            columns: new[] { "Status", "RequestedAt" },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Notification_StudentId_IsRead_CreatedAt",
            table: "Notification",
            columns: new[] { "StudentId", "IsRead", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_EventRegistration_StudentId",
            table: "EventRegistration",
            column: "StudentId");

        migrationBuilder.CreateIndex(
            name: "IX_Event_StartDate_Title",
            table: "Event",
            columns: new[] { "StartDate", "Title" },
            filter: "[DeletedAt] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_AuditLog_ActorStudentId",
            table: "AuditLog",
            column: "ActorStudentId");

        migrationBuilder.CreateIndex(
            name: "IX_AuditLog_EntityType_EntityId",
            table: "AuditLog",
            columns: new[] { "EntityType", "EntityId" });

        migrationBuilder.CreateIndex(
            name: "IX_AuditLog_OccurredAt",
            table: "AuditLog",
            column: "OccurredAt");
    }
}
