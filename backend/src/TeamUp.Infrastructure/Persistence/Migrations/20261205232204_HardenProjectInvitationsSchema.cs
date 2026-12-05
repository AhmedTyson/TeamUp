using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeamUp.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261205232204_HardenProjectInvitationsSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ProjectInvitation_ProjectId_Status_CreatedAt",
            table: "ProjectInvitation");

        migrationBuilder.DropIndex(
            name: "IX_ProjectInvitation_StudentId_Status_CreatedAt",
            table: "ProjectInvitation");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Notification_Type",
            table: "Notification");

        migrationBuilder.AddColumn<DateTime>(
            name: "ExpiresAt",
            table: "ProjectInvitation",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ProposedRole",
            table: "ProjectInvitation",
            type: "nvarchar(60)",
            maxLength: 60,
            nullable: false,
            defaultValue: "Member");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectInvitation_ProjectId_Status_CreatedAt_InvitationId",
            table: "ProjectInvitation",
            columns: new[] { "ProjectId", "Status", "CreatedAt", "InvitationId" });

        migrationBuilder.CreateIndex(
            name: "IX_ProjectInvitation_StudentId_Status_CreatedAt_InvitationId",
            table: "ProjectInvitation",
            columns: new[] { "StudentId", "Status", "CreatedAt", "InvitationId" });

        migrationBuilder.AddCheckConstraint(
            name: "CK_Notification_Type",
            table: "Notification",
            sql: "[Type] IN ('ApplicationStatus', 'TaskAssigned', 'BadgeEarned', 'EventReminder', 'ProjectInvitation')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ProjectInvitation_ProjectId_Status_CreatedAt_InvitationId",
            table: "ProjectInvitation");

        migrationBuilder.DropIndex(
            name: "IX_ProjectInvitation_StudentId_Status_CreatedAt_InvitationId",
            table: "ProjectInvitation");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Notification_Type",
            table: "Notification");

        migrationBuilder.DropColumn(
            name: "ExpiresAt",
            table: "ProjectInvitation");

        migrationBuilder.DropColumn(
            name: "ProposedRole",
            table: "ProjectInvitation");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectInvitation_ProjectId_Status_CreatedAt",
            table: "ProjectInvitation",
            columns: new[] { "ProjectId", "Status", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_ProjectInvitation_StudentId_Status_CreatedAt",
            table: "ProjectInvitation",
            columns: new[] { "StudentId", "Status", "CreatedAt" });

        migrationBuilder.AddCheckConstraint(
            name: "CK_Notification_Type",
            table: "Notification",
            sql: "[Type] IN ('ApplicationStatus', 'TaskAssigned', 'BadgeEarned', 'EventReminder')");
    }
}
