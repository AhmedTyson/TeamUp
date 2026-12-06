using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TeamUp.Domain.Entities;
using TeamUp.Domain.Enums;

namespace TeamUp.Infrastructure.Persistence.Configurations;

#region Skills

public sealed class SkillConfig : IEntityTypeConfiguration<Skill>
{
    public void Configure(EntityTypeBuilder<Skill> builder)
    {
        builder.HasKey(x => x.SkillId);
        builder.Property(x => x.Name).HasMaxLength(60).IsRequired();
        builder.Property(x => x.Category).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(250);
        builder.HasIndex(x => x.Name).IsUnique().HasFilter(Sql.NotDeleted);
        builder.HasIndex(x => new { x.Category, x.Name }).HasFilter(Sql.NotDeleted);
    }
}

public sealed class StudentSkillConfig : IEntityTypeConfiguration<StudentSkill>
{
    public void Configure(EntityTypeBuilder<StudentSkill> builder)
    {
        builder.HasKey(x => new { x.StudentId, x.SkillId });
        builder.Property(x => x.YearsOfExperience).HasColumnType("decimal(3,1)").HasDefaultValue(0m);
        builder.HasOne(x => x.Student).WithMany(s => s.Skills).HasForeignKey(x => x.StudentId);
        builder.HasOne(x => x.Skill).WithMany().HasForeignKey(x => x.SkillId);
        builder.ToTable(t => t.HasCheckConstraint("CK_StudentSkill_Years", "[YearsOfExperience] >= 0"));
    }
}

#endregion

#region Projects, Membership & Tasks

public sealed class ProjectConfig : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> builder)
    {
        builder.HasKey(x => x.ProjectId);
        builder.Property(x => x.Title).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(5000).IsRequired(); // SEC-02: bounded length prevents oversized payload abuse
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.Status).HasDefaultValue(ProjectStatus.Recruiting);
        builder.Property(x => x.CoverImageUrl).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne(x => x.Creator).WithMany().HasForeignKey(x => x.CreatorId);
        builder.HasIndex(x => x.CreatorId);
        builder.HasIndex(x => new { x.Status, x.CreatedAt, x.ProjectId }).IsDescending(false, true, true).HasFilter(Sql.NotDeleted);
        builder.HasIndex(x => new { x.CreatedAt, x.ProjectId }).IsDescending(true, true).HasFilter(Sql.NotDeleted);
        builder.ToTable(t => t.HasCheckConstraint("CK_Project_MaxTeamSize", "[MaxTeamSize] >= 1"));
    }
}

public sealed class ProjectRequiredSkillConfig : IEntityTypeConfiguration<ProjectRequiredSkill>
{
    public void Configure(EntityTypeBuilder<ProjectRequiredSkill> builder)
    {
        builder.HasKey(x => new { x.ProjectId, x.SkillId });
        builder.Property(x => x.RequiredYearsOfExperience).HasColumnType("decimal(3,1)");
        builder.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId);
        builder.HasOne(x => x.Skill).WithMany().HasForeignKey(x => x.SkillId);
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_ProjectRequiredSkill_RequiredYears",
            "[RequiredYearsOfExperience] IS NULL OR [RequiredYearsOfExperience] >= 0"));
    }
}

public sealed class ProjectMemberConfig : IEntityTypeConfiguration<ProjectMember>
{
    public void Configure(EntityTypeBuilder<ProjectMember> builder)
    {
        builder.HasKey(x => new { x.ProjectId, x.StudentId });
        builder.Property(x => x.Role).HasMaxLength(60).IsRequired();
        builder.Property(x => x.JoinedAt).HasDefaultValueSql("SYSUTCDATETIME()");
        builder.HasOne(x => x.Project).WithMany(p => p.Members).HasForeignKey(x => x.ProjectId);
        builder.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId);
        builder.HasIndex(x => x.StudentId);
    }
}

public sealed class ProjectApplicationConfig : IEntityTypeConfiguration<ProjectApplication>
{
    public void Configure(EntityTypeBuilder<ProjectApplication> builder)
    {
        builder.HasKey(x => x.ApplicationId);
        builder.Property(x => x.Message).HasMaxLength(500);
        builder.Property(x => x.AppliedAt).HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.Status).HasDefaultValue(ApplicationStatus.Pending);
        builder.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId);
        builder.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId);
        // One open application per student per project; re-applying after a rejection is allowed.
        builder.HasIndex(x => new { x.ProjectId, x.StudentId }).IsUnique()
            .HasFilter("[DeletedAt] IS NULL AND [Status] = 'Pending'");
        builder.HasIndex(x => x.StudentId);
        builder.HasIndex(x => new { x.ProjectId, x.Status, x.AppliedAt, x.ApplicationId }).HasFilter(Sql.NotDeleted);
    }
}

public sealed class ProjectInvitationConfig : IEntityTypeConfiguration<ProjectInvitation>
{
    public void Configure(EntityTypeBuilder<ProjectInvitation> builder)
    {
        builder.HasKey(x => x.InvitationId);
        builder.Property(x => x.ProposedRole).HasMaxLength(60).IsRequired().HasDefaultValue("Member");
        builder.Property(x => x.Message).HasMaxLength(500);
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.ExpiresAt);
        builder.Property(x => x.Status).HasDefaultValue(InvitationStatus.Pending);
        builder.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId);
        builder.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId);
        builder.HasOne(x => x.Sender).WithMany().HasForeignKey(x => x.SenderId);
        // Prevent duplicate active (Pending) invitations for the same project and student, including under concurrency.
        builder.HasIndex(x => new { x.ProjectId, x.StudentId }).IsUnique()
            .HasFilter("[DeletedAt] IS NULL AND [Status] = 'Pending'");
        builder.HasIndex(x => new { x.StudentId, x.Status, x.CreatedAt, x.InvitationId });
        builder.HasIndex(x => new { x.ProjectId, x.Status, x.CreatedAt, x.InvitationId });
    }
}

public sealed class ProjectTaskConfig : IEntityTypeConfiguration<ProjectTask>
{
    public void Configure(EntityTypeBuilder<ProjectTask> builder)
    {
        builder.HasKey(x => x.TaskId);
        builder.Property(x => x.Title).HasMaxLength(150).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.Status).HasDefaultValue(ProjectTaskStatus.Todo);
        builder.HasOne(x => x.Project).WithMany(p => p.Tasks).HasForeignKey(x => x.ProjectId);
        builder.HasOne(x => x.AssignedStudent).WithMany().HasForeignKey(x => x.AssignedStudentId).IsRequired(false);
        builder.HasIndex(x => new { x.ProjectId, x.Status, x.TaskId }).HasFilter(Sql.NotDeleted);
        builder.HasIndex(x => x.AssignedStudentId);
    }
}

#endregion
