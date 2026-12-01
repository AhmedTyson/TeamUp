// Date: 2026-11-24
// Purpose: Unit tests verifying Freelancer-style weighted project recommendation scoring and exclusion rules.

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TeamUp.Application.Common.Exceptions;
using TeamUp.Application.Common.Security;
using TeamUp.Application.Services;
using TeamUp.Domain.Entities;
using TeamUp.Domain.Enums;
using TeamUp.Infrastructure.Persistence;

namespace TeamUp.UnitTests;

public class ProjectMatchingTests
{
    [Fact]
    public void MandatorySkillMatch_OutranksOptionalSkillMatch_AndInterestOnlyMatch()
    {
        var studentSkills = new Dictionary<int, (string SkillName, ProficiencyLevel Level)>
        {
            [1] = ("React", ProficiencyLevel.Advanced),
            [2] = ("Python", ProficiencyLevel.Intermediate),
        };
        var interests = new[] { "Robotics" };

        var mandatoryResult = ProjectRecommendationService.ComputeMatchScore(
            studentSkills,
            interests,
            [(1, "React", ProficiencyLevel.Intermediate, true), (3, "Docker", ProficiencyLevel.Beginner, false)],
            "Vision Console",
            "React dashboard");

        var optionalResult = ProjectRecommendationService.ComputeMatchScore(
            studentSkills,
            interests,
            [(3, "Docker", ProficiencyLevel.Intermediate, true), (1, "React", ProficiencyLevel.Intermediate, false)],
            "Infra Mesh",
            "Container orchestration");

        var interestOnlyResult = ProjectRecommendationService.ComputeMatchScore(
            studentSkills,
            interests,
            [(3, "Docker", ProficiencyLevel.Intermediate, true)],
            "Robotics Telemetry",
            "Embedded control bus");

        Assert.True(mandatoryResult.Score > optionalResult.Score);
        Assert.True(optionalResult.Score > interestOnlyResult.Score);
        Assert.Equal(10, interestOnlyResult.Score);
    }

    [Fact]
    public void ProficiencyBonus_RewardsProportionalProgressionAcrossSixLevels()
    {
        var beginnerSkills = new Dictionary<int, (string, ProficiencyLevel)> { [1] = ("C#", ProficiencyLevel.Beginner) };
        var proficientSkills = new Dictionary<int, (string, ProficiencyLevel)> { [1] = ("C#", ProficiencyLevel.Proficient) };
        var advancedSkills = new Dictionary<int, (string, ProficiencyLevel)> { [1] = ("C#", ProficiencyLevel.Advanced) };
        var expertSkills = new Dictionary<int, (string, ProficiencyLevel)> { [1] = ("C#", ProficiencyLevel.Expert) };
        var required = new[] { (1, "C#", ProficiencyLevel.Advanced, true) };

        var beginner = ProjectRecommendationService.ComputeMatchScore(beginnerSkills, [], required, "API Core", "Backend");
        var proficient = ProjectRecommendationService.ComputeMatchScore(proficientSkills, [], required, "API Core", "Backend");
        var advanced = ProjectRecommendationService.ComputeMatchScore(advancedSkills, [], required, "API Core", "Backend");
        var expert = ProjectRecommendationService.ComputeMatchScore(expertSkills, [], required, "API Core", "Backend");

        Assert.Equal(82, beginner.Score);    // 80 + 10 * (1/5)
        Assert.Equal(88, proficient.Score);  // 80 + 10 * (4/5)
        Assert.Equal(90, advanced.Score);    // 80 + 10 * (5/5)
        Assert.Equal(90, expert.Score);      // capped at 1.0 -> 80 + 10
        Assert.True(beginner.Score < proficient.Score && proficient.Score < advanced.Score);
    }

    [Fact]
    public void ComputeMatchScore_IdentifiesMatchedMissingSkillsAndInterests()
    {
        var owned = new Dictionary<int, (string, ProficiencyLevel)>
        {
            [1] = ("Python", ProficiencyLevel.Advanced),
            [2] = ("React", ProficiencyLevel.Intermediate)
        };
        var required = new[]
        {
            (1, "Python", ProficiencyLevel.Intermediate, true),
            (3, "Docker", ProficiencyLevel.Beginner, true),
            (2, "React", ProficiencyLevel.Beginner, false)
        };

        var result = ProjectRecommendationService.ComputeMatchScore(
            owned,
            ["Computer Vision", "Finance"],
            required,
            "Computer Vision Traffic Monitor",
            "Live street analytics pipeline");

        Assert.Equal(new[] { "Python", "React" }, result.MatchedSkills);
        Assert.Equal(new[] { "Docker" }, result.MissingSkills);
        Assert.Equal(new[] { "Computer Vision" }, result.MatchedInterests);
        Assert.True(result.Score >= 60);
    }

    [Fact]
    public void OptionalOnlyProject_CanReachFullSkillsBucket()
    {
        var studentSkills = new Dictionary<int, (string, ProficiencyLevel)>
        {
            [1] = ("React", ProficiencyLevel.Advanced),
            [2] = ("TypeScript", ProficiencyLevel.Intermediate),
        };

        // A project that lists only nice-to-have skills should still be able to reach the top of the ranking
        // for a student who matches all of them (80 skills bucket + 10 proficiency bucket).
        var result = ProjectRecommendationService.ComputeMatchScore(
            studentSkills,
            [],
            [(1, "React", ProficiencyLevel.Intermediate, false), (2, "TypeScript", ProficiencyLevel.Beginner, false)],
            "Design System",
            "Component library");

        Assert.Equal(90, result.Score);
        Assert.Equal(new[] { "React", "TypeScript" }, result.MatchedSkills);
        Assert.Empty(result.MissingSkills);
    }

    [Fact]
    public async Task GetRecommendedProjects_ExcludesFullJoinedCreatedAndAppliedProjects()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        using var db = new AppDbContext(options);
        db.Database.EnsureCreated();

        var uni = new University { Name = "Cairo University", City = "Giza", Country = "Egypt" };
        var faculty = new Faculty { Name = "FCAI", Code = "FCAI", University = uni };
        db.Universities.Add(uni);
        db.Faculties.Add(faculty);
        await db.SaveChangesAsync();

        var targetStudent = new Student { Email = "s1@cu.edu.eg", PasswordHash = "h", FirstName = "A", LastName = "B", AcademicYear = 3, FacultyId = faculty.FacultyId };
        var lead = new Student { Email = "lead@cu.edu.eg", PasswordHash = "h", FirstName = "Lead", LastName = "Dev", AcademicYear = 4, FacultyId = faculty.FacultyId };
        var member2 = new Student { Email = "m2@cu.edu.eg", PasswordHash = "h", FirstName = "M2", LastName = "Dev", AcademicYear = 2, FacultyId = faculty.FacultyId };
        var skill = new Skill { Name = "TypeScript", Category = "Frontend" };
        db.Students.AddRange(targetStudent, lead, member2);
        db.Skills.Add(skill);
        await db.SaveChangesAsync();

        db.StudentSkills.Add(new StudentSkill { StudentId = targetStudent.StudentId, SkillId = skill.SkillId, ProficiencyLevel = ProficiencyLevel.Advanced, YearsOfExperience = 2 });

        var eligible = new Project { Title = "Eligible Squad", Description = "Needs TS", MaxTeamSize = 4, CreatorId = lead.StudentId, Status = ProjectStatus.Recruiting };
        var ownProject = new Project { Title = "Own Squad", Description = "Creator", MaxTeamSize = 4, CreatorId = targetStudent.StudentId, Status = ProjectStatus.Recruiting };
        var fullProject = new Project { Title = "Full Squad", Description = "No seats", MaxTeamSize = 2, CreatorId = lead.StudentId, Status = ProjectStatus.Recruiting };
        var joinedProject = new Project { Title = "Joined Squad", Description = "Member", MaxTeamSize = 5, CreatorId = lead.StudentId, Status = ProjectStatus.Recruiting };
        var appliedProject = new Project { Title = "Applied Squad", Description = "Pending app", MaxTeamSize = 5, CreatorId = lead.StudentId, Status = ProjectStatus.Recruiting };
        db.Projects.AddRange(eligible, ownProject, fullProject, joinedProject, appliedProject);
        await db.SaveChangesAsync();

        db.ProjectMembers.AddRange(
            new ProjectMember { ProjectId = eligible.ProjectId, StudentId = lead.StudentId, Role = "Team Lead" },
            new ProjectMember { ProjectId = ownProject.ProjectId, StudentId = targetStudent.StudentId, Role = "Team Lead" },
            new ProjectMember { ProjectId = fullProject.ProjectId, StudentId = lead.StudentId, Role = "Team Lead" },
            new ProjectMember { ProjectId = fullProject.ProjectId, StudentId = member2.StudentId, Role = "Member" },
            new ProjectMember { ProjectId = joinedProject.ProjectId, StudentId = lead.StudentId, Role = "Team Lead" },
            new ProjectMember { ProjectId = joinedProject.ProjectId, StudentId = targetStudent.StudentId, Role = "Member" },
            new ProjectMember { ProjectId = appliedProject.ProjectId, StudentId = lead.StudentId, Role = "Team Lead" }
        );
        db.ProjectApplications.Add(new ProjectApplication { ProjectId = appliedProject.ProjectId, StudentId = targetStudent.StudentId, Status = ApplicationStatus.Pending });

        foreach (var p in new[] { eligible, ownProject, fullProject, joinedProject, appliedProject })
        {
            db.ProjectRequiredSkills.Add(new ProjectRequiredSkill { ProjectId = p.ProjectId, SkillId = skill.SkillId, RequiredLevel = ProficiencyLevel.Intermediate, IsMandatory = true });
        }
        await db.SaveChangesAsync();

        var svc = new ProjectRecommendationService(db);
        var results = await svc.GetRecommendedProjectsForStudentAsync(targetStudent.StudentId, maxResults: 10, minMatchPercentage: 1);

        var match = Assert.Single(results);
        Assert.Equal(eligible.ProjectId, match.ProjectId);
        Assert.Equal(3, match.OpenSeats);
        Assert.Equal(90, match.MatchPercentage);
    }

    [Fact]
    public async Task GetRecommendedProjectsBatch_MatchesSingleStudentSemantics()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        using var db = new AppDbContext(options);
        db.Database.EnsureCreated();

        var uni = new University { Name = "Cairo University", City = "Giza", Country = "Egypt" };
        var faculty = new Faculty { Name = "FCAI", Code = "FCAI", University = uni };
        db.Universities.Add(uni);
        db.Faculties.Add(faculty);
        await db.SaveChangesAsync();

        var seeker = new Student { Email = "seeker@cu.edu.eg", PasswordHash = "h", FirstName = "A", LastName = "B", AcademicYear = 3, FacultyId = faculty.FacultyId };
        var lead = new Student { Email = "lead2@cu.edu.eg", PasswordHash = "h", FirstName = "Lead", LastName = "Dev", AcademicYear = 4, FacultyId = faculty.FacultyId };
        var skill = new Skill { Name = "TypeScript", Category = "Frontend" };
        db.Students.AddRange(seeker, lead);
        db.Skills.Add(skill);
        await db.SaveChangesAsync();

        db.StudentSkills.Add(new StudentSkill { StudentId = seeker.StudentId, SkillId = skill.SkillId, ProficiencyLevel = ProficiencyLevel.Advanced, YearsOfExperience = 2 });

        var eligible = new Project { Title = "Eligible Squad", Description = "Needs TS", MaxTeamSize = 4, CreatorId = lead.StudentId, Status = ProjectStatus.Recruiting };
        var appliedProject = new Project { Title = "Applied Squad", Description = "Pending app", MaxTeamSize = 5, CreatorId = lead.StudentId, Status = ProjectStatus.Recruiting };
        var fullProject = new Project { Title = "Full Squad", Description = "No seats", MaxTeamSize = 1, CreatorId = lead.StudentId, Status = ProjectStatus.Recruiting };
        var closedProject = new Project { Title = "Closed Squad", Description = "Done", MaxTeamSize = 5, CreatorId = lead.StudentId, Status = ProjectStatus.Completed };
        db.Projects.AddRange(eligible, appliedProject, fullProject, closedProject);
        await db.SaveChangesAsync();

        db.ProjectMembers.AddRange(
            new ProjectMember { ProjectId = eligible.ProjectId, StudentId = lead.StudentId, Role = "Team Lead" },
            new ProjectMember { ProjectId = appliedProject.ProjectId, StudentId = lead.StudentId, Role = "Team Lead" },
            new ProjectMember { ProjectId = fullProject.ProjectId, StudentId = lead.StudentId, Role = "Team Lead" },
            new ProjectMember { ProjectId = closedProject.ProjectId, StudentId = lead.StudentId, Role = "Team Lead" });
        db.ProjectApplications.Add(new ProjectApplication { ProjectId = appliedProject.ProjectId, StudentId = seeker.StudentId, Status = ApplicationStatus.Pending });
        foreach (var p in new[] { eligible, appliedProject, fullProject, closedProject })
        {
            db.ProjectRequiredSkills.Add(new ProjectRequiredSkill { ProjectId = p.ProjectId, SkillId = skill.SkillId, RequiredLevel = ProficiencyLevel.Intermediate, IsMandatory = true });
        }
        await db.SaveChangesAsync();

        var svc = new ProjectRecommendationService(db);
        var batch = await svc.GetRecommendedProjectsForStudentsAsync(
            new[] { seeker.StudentId, lead.StudentId }, maxResults: 10, minMatchPercentage: 1);

        // The seeker only sees the eligible project (applied/full/closed are excluded), exactly like the single-student call.
        var single = await svc.GetRecommendedProjectsForStudentAsync(seeker.StudentId, maxResults: 10, minMatchPercentage: 1);
        Assert.Equal(
            single.Select(x => x.ProjectId),
            batch[seeker.StudentId].Select(x => x.ProjectId));
        var match = Assert.Single(batch[seeker.StudentId]);
        Assert.Equal(eligible.ProjectId, match.ProjectId);
        Assert.Equal(90, match.MatchPercentage);

        // The lead created or joined every project, so nothing is recommended to them.
        Assert.Empty(batch[lead.StudentId]);
    }

    [Fact]
    public void ProficiencyLevelExtensions_CoversAllSixLevelsInStrictlyAscendingOrder()
    {
        var levels = Enum.GetValues<ProficiencyLevel>();
        Assert.Equal(
            [
                ProficiencyLevel.Beginner,
                ProficiencyLevel.Elementary,
                ProficiencyLevel.Intermediate,
                ProficiencyLevel.Proficient,
                ProficiencyLevel.Advanced,
                ProficiencyLevel.Expert
            ],
            levels);

        double previous = 0.0;
        for (var i = 0; i < levels.Length; i++)
        {
            var rank = levels[i].ToNumericRank();
            Assert.Equal(i + 1.0, rank);
            Assert.True(rank > previous);
            previous = rank;
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => ((ProficiencyLevel)99).ToNumericRank());
    }

    [Fact]
    public void CandidateCompatibility_ZeroMatchedSkills_ScoresZero_EvenWhenRequiredYearsOmitted()
    {
        var candidateSkills = new Dictionary<int, ProjectRecommendationService.CandidateSkillInput>
        {
            [99] = new("Photography", ProficiencyLevel.Expert, 5m)
        };
        var required = new[]
        {
            new ProjectRecommendationService.RequiredSkillRequirement(1, "Python", ProficiencyLevel.Proficient, true, null)
        };

        var result = ProjectRecommendationService.ComputeCandidateCompatibilityScore(
            candidateSkills,
            new Dictionary<int, double>(),
            required);

        Assert.Equal(0, result.MatchPercentage);
        Assert.Equal(0.0, result.FinalScore);
        Assert.Equal(0.0, result.ExperienceMatchScore);
        Assert.Empty(result.MatchedSkills);
        Assert.Equal(["Python"], result.MissingSkills);
        Assert.Equal(["Photography"], result.AddedSkills);
    }

    [Fact]
    public void CandidateCompatibility_ScoresSixLevelsExperienceAndTeamGapContribution()
    {
        var required = new[]
        {
            new ProjectRecommendationService.RequiredSkillRequirement(1, "Python", ProficiencyLevel.Proficient, true, 2.0m),  // weight 2, rank 4
            new ProjectRecommendationService.RequiredSkillRequirement(2, "Docker", ProficiencyLevel.Elementary, false, 1.0m)  // weight 1, rank 2
        };
        // Team already has Python at Elementary (2.0), missing Docker (0.0).
        var teamBaseline = new Dictionary<int, double> { [1] = ProficiencyLevel.Elementary.ToNumericRank() };

        var candidate = new Dictionary<int, ProjectRecommendationService.CandidateSkillInput>
        {
            [1] = new("Python", ProficiencyLevel.Expert, 3.0m),       // skill 100%, exp 100%, improvement: 1.0 - 0.5 = 0.5
            [2] = new("Docker", ProficiencyLevel.Intermediate, 0.5m), // skill 100%, exp 50%,  improvement: 1.0 - 0.0 = 1.0
            [3] = new("Rust", ProficiencyLevel.Beginner, 0.5m)        // added skill not on team
        };

        var result = ProjectRecommendationService.ComputeCandidateCompatibilityScore(candidate, teamBaseline, required);

        // Skill: (2*100 + 1*100) / 3 = 100.0
        // Exp:   (2*100 + 1*50) / 3  = 83.33
        // Team:  (2*0.5 + 1*1.0) / 3 * 100 = 66.67
        // Final: 100*0.5 + 83.3333*0.2 + 66.6667*0.3 = 50 + 16.6667 + 20 = 86.67 -> 87%
        Assert.Equal(100.0, result.SkillMatchScore);
        Assert.Equal(83.33, result.ExperienceMatchScore);
        Assert.Equal(66.67, result.TeamContributionScore);
        Assert.Equal(86.67, result.FinalScore);
        Assert.Equal(87, result.MatchPercentage);
        Assert.Equal(["Python", "Docker"], result.MatchedSkills);
        Assert.Empty(result.MissingSkills);
        Assert.Equal(["Python", "Docker"], result.FilledGaps);
        Assert.Equal(["Docker", "Rust"], result.AddedSkills);
    }

    [Fact]
    public void CandidateCompatibility_WithoutRequiredYears_RenormalizesSkillAndContributionWeights()
    {
        var required = new[]
        {
            new ProjectRecommendationService.RequiredSkillRequirement(1, "React", ProficiencyLevel.Proficient, true, null)
        };
        var candidate = new Dictionary<int, ProjectRecommendationService.CandidateSkillInput>
        {
            [1] = new("React", ProficiencyLevel.Proficient, 0m)
        };

        // Gap-filling candidate reaches full 100% without needing experience requirements.
        var gapFiller = ProjectRecommendationService.ComputeCandidateCompatibilityScore(
            candidate, new Dictionary<int, double>(), required);
        // Redundant skill candidate scores 62.5% (50 / (50 + 30)).
        var redundant = ProjectRecommendationService.ComputeCandidateCompatibilityScore(
            candidate, new Dictionary<int, double> { [1] = ProficiencyLevel.Proficient.ToNumericRank() }, required);

        Assert.Equal(100, gapFiller.MatchPercentage);
        Assert.Equal(0.0, gapFiller.ExperienceMatchScore);
        Assert.Equal(62.5, redundant.FinalScore);
        Assert.Equal(63, redundant.MatchPercentage);
    }

    [Fact]
    public async Task GetRecommendedCandidates_EnforcesCreatorAuthExclusionsAndRanksByCompatibility()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        using var db = new AppDbContext(options);
        db.Database.EnsureCreated();

        var uni = new University { Name = "Cairo University", City = "Giza", Country = "Egypt" };
        var faculty = new Faculty { Name = "FCAI", Code = "FCAI", University = uni };
        db.Universities.Add(uni);
        db.Faculties.Add(faculty);
        await db.SaveChangesAsync();

        var creator = new Student { Email = "lead@cu.edu.eg", PasswordHash = "h", FirstName = "Lead", LastName = "Owner", AcademicYear = 4, FacultyId = faculty.FacultyId };
        var member = new Student { Email = "mem@cu.edu.eg", PasswordHash = "h", FirstName = "Team", LastName = "Member", AcademicYear = 3, FacultyId = faculty.FacultyId };
        var pendingApp = new Student { Email = "app@cu.edu.eg", PasswordHash = "h", FirstName = "Pending", LastName = "Applicant", AcademicYear = 2, FacultyId = faculty.FacultyId };
        var admin = new Student { Email = "admin@cu.edu.eg", PasswordHash = "h", FirstName = "Plat", LastName = "Admin", AcademicYear = 4, Role = UserRole.PlatformAdmin, FacultyId = faculty.FacultyId };
        var expertCandidate = new Student { Email = "expert@cu.edu.eg", PasswordHash = "h", FirstName = "Nour", LastName = "Expert", AcademicYear = 4, FacultyId = faculty.FacultyId };
        var elementaryCandidate = new Student { Email = "elem@cu.edu.eg", PasswordHash = "h", FirstName = "Ali", LastName = "Elem", AcademicYear = 1, FacultyId = faculty.FacultyId };
        var unrelatedCandidate = new Student { Email = "unrel@cu.edu.eg", PasswordHash = "h", FirstName = "Zero", LastName = "Overlap", AcademicYear = 2, FacultyId = faculty.FacultyId };

        var python = new Skill { Name = "Python", Category = "Backend" };
        var photo = new Skill { Name = "Photography", Category = "Media" };
        db.Students.AddRange(creator, member, pendingApp, admin, expertCandidate, elementaryCandidate, unrelatedCandidate);
        db.Skills.AddRange(python, photo);
        await db.SaveChangesAsync();

        db.StudentSkills.AddRange(
            new StudentSkill { StudentId = expertCandidate.StudentId, SkillId = python.SkillId, ProficiencyLevel = ProficiencyLevel.Expert, YearsOfExperience = 3m },
            new StudentSkill { StudentId = elementaryCandidate.StudentId, SkillId = python.SkillId, ProficiencyLevel = ProficiencyLevel.Elementary, YearsOfExperience = 0.5m },
            new StudentSkill { StudentId = pendingApp.StudentId, SkillId = python.SkillId, ProficiencyLevel = ProficiencyLevel.Expert, YearsOfExperience = 4m },
            new StudentSkill { StudentId = admin.StudentId, SkillId = python.SkillId, ProficiencyLevel = ProficiencyLevel.Expert, YearsOfExperience = 5m },
            new StudentSkill { StudentId = unrelatedCandidate.StudentId, SkillId = photo.SkillId, ProficiencyLevel = ProficiencyLevel.Expert, YearsOfExperience = 5m });

        var project = new Project { Title = "ML Squad", Description = "Python ML", MaxTeamSize = 4, CreatorId = creator.StudentId, Status = ProjectStatus.Recruiting };
        db.Projects.Add(project);
        await db.SaveChangesAsync();

        db.ProjectMembers.AddRange(
            new ProjectMember { ProjectId = project.ProjectId, StudentId = creator.StudentId, Role = "Team Lead" },
            new ProjectMember { ProjectId = project.ProjectId, StudentId = member.StudentId, Role = "Member" });
        db.ProjectApplications.Add(new ProjectApplication { ProjectId = project.ProjectId, StudentId = pendingApp.StudentId, Status = ApplicationStatus.Pending });
        db.ProjectRequiredSkills.Add(new ProjectRequiredSkill { ProjectId = project.ProjectId, SkillId = python.SkillId, RequiredLevel = ProficiencyLevel.Proficient, IsMandatory = true, RequiredYearsOfExperience = 2m });
        await db.SaveChangesAsync();

        var svc = new ProjectRecommendationService(db);

        await Assert.ThrowsAsync<ForbiddenException>(() => svc.GetRecommendedCandidatesForProjectAsync(member.StudentId, project.ProjectId));
        await Assert.ThrowsAsync<NotFoundException>(() => svc.GetRecommendedCandidatesForProjectAsync(creator.StudentId, 99999));

        var results = await svc.GetRecommendedCandidatesForProjectAsync(creator.StudentId, project.ProjectId, maxResults: 10, minMatchPercentage: 1);

        Assert.Equal(2, results.Count);
        Assert.Equal(expertCandidate.StudentId, results[0].StudentId);
        Assert.Equal(100, results[0].MatchPercentage);
        Assert.Equal(elementaryCandidate.StudentId, results[1].StudentId);
        Assert.True(results[0].FinalScore > results[1].FinalScore);
        Assert.DoesNotContain(results, r => r.StudentId == unrelatedCandidate.StudentId);
        Assert.DoesNotContain(results, r => r.StudentId == pendingApp.StudentId);
        Assert.DoesNotContain(results, r => r.StudentId == admin.StudentId);
    }
}
