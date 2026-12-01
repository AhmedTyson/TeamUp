using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeamUp.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261129065300_AddProjectRequiredSkillYears : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "RequiredYearsOfExperience",
            table: "ProjectRequiredSkill",
            type: "decimal(3,1)",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProjectRequiredSkill_RequiredYears",
            table: "ProjectRequiredSkill",
            sql: "[RequiredYearsOfExperience] IS NULL OR [RequiredYearsOfExperience] >= 0");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_ProjectRequiredSkill_RequiredYears",
            table: "ProjectRequiredSkill");

        migrationBuilder.DropColumn(
            name: "RequiredYearsOfExperience",
            table: "ProjectRequiredSkill");
    }
}
