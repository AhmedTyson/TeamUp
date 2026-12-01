using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeamUp.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261201191814_ExpandProficiencyLevelsToSix : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_StudentSkill_ProficiencyLevel",
            table: "StudentSkill");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ProjectRequiredSkill_RequiredLevel",
            table: "ProjectRequiredSkill");

        migrationBuilder.AddCheckConstraint(
            name: "CK_StudentSkill_ProficiencyLevel",
            table: "StudentSkill",
            sql: "[ProficiencyLevel] IN ('Beginner', 'Elementary', 'Intermediate', 'Proficient', 'Advanced', 'Expert')");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProjectRequiredSkill_RequiredLevel",
            table: "ProjectRequiredSkill",
            sql: "[RequiredLevel] IN ('Beginner', 'Elementary', 'Intermediate', 'Proficient', 'Advanced', 'Expert')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_StudentSkill_ProficiencyLevel",
            table: "StudentSkill");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ProjectRequiredSkill_RequiredLevel",
            table: "ProjectRequiredSkill");

        migrationBuilder.AddCheckConstraint(
            name: "CK_StudentSkill_ProficiencyLevel",
            table: "StudentSkill",
            sql: "[ProficiencyLevel] IN ('Beginner', 'Intermediate', 'Advanced')");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProjectRequiredSkill_RequiredLevel",
            table: "ProjectRequiredSkill",
            sql: "[RequiredLevel] IN ('Beginner', 'Intermediate', 'Advanced')");
    }
}
