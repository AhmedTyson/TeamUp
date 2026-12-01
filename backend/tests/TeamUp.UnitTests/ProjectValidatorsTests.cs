using TeamUp.Application.Projects;
using TeamUp.Application.Projects.Validators;
using TeamUp.Domain.Enums;

namespace TeamUp.UnitTests;

public class ProjectValidatorsTests
{
    private readonly CreateProjectRequestValidator _createProjectValidator = new();
    private readonly UpsertRequiredSkillRequestValidator _upsertSkillValidator = new();
    private readonly ReviewProjectApplicationRequestValidator _reviewAppValidator = new();
    private readonly CreateProjectTaskRequestValidator _createTaskValidator = new();

    [Fact]
    public void CreateProject_ValidRequest_Passes()
    {
        var req = new CreateProjectRequest("AI Drone Platform", "Autonomous drone vision", 4);
        var res = _createProjectValidator.Validate(req);
        Assert.True(res.IsValid);
    }

    [Theory]
    [InlineData("", "Valid description", 4)]
    [InlineData("Valid Title", "", 4)]
    [InlineData("Valid Title", "Valid description", 0)]
    [InlineData("Valid Title", "Valid description", 25)]
    public void CreateProject_InvalidFields_Fails(string title, string description, int teamSize)
    {
        var req = new CreateProjectRequest(title, description, teamSize);
        var res = _createProjectValidator.Validate(req);
        Assert.False(res.IsValid);
    }

    [Theory]
    [InlineData(ApplicationStatus.Accepted, true)]
    [InlineData(ApplicationStatus.Rejected, true)]
    [InlineData(ApplicationStatus.Pending, false)]
    [InlineData(ApplicationStatus.Withdrawn, false)]
    public void ReviewApplication_StatusValidation(ApplicationStatus status, bool expectedValid)
    {
        var req = new ReviewProjectApplicationRequest(status);
        var res = _reviewAppValidator.Validate(req);
        Assert.Equal(expectedValid, res.IsValid);
    }

    [Fact]
    public void CreateTask_EmptyTitle_Fails()
    {
        var req = new CreateProjectTaskRequest("", "Description", null, TaskPriority.Medium);
        var res = _createTaskValidator.Validate(req);
        Assert.False(res.IsValid);
        Assert.Contains(res.Errors, e => e.PropertyName == "Title");
    }

    [Theory]
    [InlineData(ProficiencyLevel.Beginner, null, true)]
    [InlineData(ProficiencyLevel.Elementary, 0.5, true)]
    [InlineData(ProficiencyLevel.Intermediate, 1.5, true)]
    [InlineData(ProficiencyLevel.Proficient, 2.5, true)]
    [InlineData(ProficiencyLevel.Advanced, 4.0, true)]
    [InlineData(ProficiencyLevel.Expert, 50.0, true)]
    [InlineData(ProficiencyLevel.Proficient, -0.5, false)]
    [InlineData(ProficiencyLevel.Expert, 50.5, false)]
    [InlineData((ProficiencyLevel)99, 1.0, false)]
    public void UpsertRequiredSkill_ValidatesSixLevelsAndRequiredYears(ProficiencyLevel level, double? years, bool expectedValid)
    {
        var req = new UpsertRequiredSkillRequest(level, true, years.HasValue ? (decimal)years.Value : null);
        var res = _upsertSkillValidator.Validate(req);
        Assert.Equal(expectedValid, res.IsValid);
    }
}
