using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeamUp.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261202235500_AddProjectInvitations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProjectInvitation",
            columns: table => new
            {
                InvitationId = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ProjectId = table.Column<int>(type: "int", nullable: false),
                StudentId = table.Column<int>(type: "int", nullable: false),
                SenderId = table.Column<int>(type: "int", nullable: false),
                Message = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                Status = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false, defaultValue: "Pending"),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                RespondedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProjectInvitation", x => x.InvitationId);
                table.CheckConstraint("CK_ProjectInvitation_Status", "[Status] IN ('Pending', 'Accepted', 'Rejected', 'Cancelled')");
                table.ForeignKey(
                    name: "FK_ProjectInvitation_Project_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Project",
                    principalColumn: "ProjectId",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProjectInvitation_Student_SenderId",
                    column: x => x.SenderId,
                    principalTable: "Student",
                    principalColumn: "StudentId",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ProjectInvitation_Student_StudentId",
                    column: x => x.StudentId,
                    principalTable: "Student",
                    principalColumn: "StudentId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProjectInvitation_ProjectId_Status_CreatedAt",
            table: "ProjectInvitation",
            columns: new[] { "ProjectId", "Status", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_ProjectInvitation_ProjectId_StudentId",
            table: "ProjectInvitation",
            columns: new[] { "ProjectId", "StudentId" },
            unique: true,
            filter: "[DeletedAt] IS NULL AND [Status] = 'Pending'");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectInvitation_SenderId",
            table: "ProjectInvitation",
            column: "SenderId");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectInvitation_StudentId_Status_CreatedAt",
            table: "ProjectInvitation",
            columns: new[] { "StudentId", "Status", "CreatedAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ProjectInvitation");
    }
}
