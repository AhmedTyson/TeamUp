using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using TeamUp.Application.Auth;
using TeamUp.Application.Common.Models;
using TeamUp.Application.Projects;
using TeamUp.Application.Skills;
using TeamUp.Domain.Enums;

namespace TeamUp.IntegrationTests;

public class ProjectsTeamsTasksTests(TeamUpApiFactory factory) : IClassFixture<TeamUpApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _anonymous = factory.CreateClient();

    private static async Task<T> GetDataAsync<T>(HttpResponseMessage res)
    {
        var envelope = await res.Content.ReadFromJsonAsync<BaseResponse<T>>(JsonOptions);
        Assert.NotNull(envelope);
        Assert.True(envelope.Success);
        Assert.NotNull(envelope.Data);
        return envelope.Data;
    }

    [Fact]
    public async Task ProjectApplicationAndTaskLifecycle_WorksEndToEnd()
    {
        var creator = await RegisterClientAsync("creator");
        var applicant = await RegisterClientAsync("applicant");

        var createProject = await creator.PostAsJsonAsync("/api/v1/projects", new CreateProjectRequest(
            "TeamUp Test Project", "Integration test project", 2));
        Assert.Equal(HttpStatusCode.Created, createProject.StatusCode);
        var project = await GetDataAsync<ProjectDetailDto>(createProject);
        Assert.NotNull(project);
        Assert.Single(project.Members);
        Assert.Equal("Team Lead", project.Members[0].Role);

        var apply = await applicant.PostAsJsonAsync($"/api/v1/projects/{project.ProjectId}/applications",
            new CreateProjectApplicationRequest("I would like to contribute."));
        Assert.Equal(HttpStatusCode.Created, apply.StatusCode);
        var application = await GetDataAsync<ProjectApplicationDto>(apply);
        Assert.NotNull(application);

        var listApplications = await creator.GetAsync($"/api/v1/projects/{project.ProjectId}/applications");
        Assert.Equal(HttpStatusCode.OK, listApplications.StatusCode);

        var accept = await creator.PatchAsJsonAsync($"/api/v1/projects/{project.ProjectId}/applications/{application.ApplicationId}",
            new ReviewProjectApplicationRequest(TeamUp.Domain.Enums.ApplicationStatus.Accepted));
        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);

        var membersRes = await creator.GetAsync($"/api/v1/projects/{project.ProjectId}/members");
        Assert.Equal(HttpStatusCode.OK, membersRes.StatusCode);
        var members = await GetDataAsync<List<ProjectMemberDto>>(membersRes);
        Assert.NotNull(members);
        Assert.Equal(2, members.Count);

        var createTask = await applicant.PostAsJsonAsync($"/api/v1/projects/{project.ProjectId}/tasks",
            new CreateProjectTaskRequest("Implement API", "Build the endpoint", DateTime.UtcNow.AddDays(2)));
        Assert.Equal(HttpStatusCode.Created, createTask.StatusCode);
        Assert.NotNull(createTask.Headers.Location);
        var task = await GetDataAsync<ProjectTaskDto>(createTask);
        Assert.NotNull(task);

        var assign = await creator.PutAsJsonAsync($"/api/v1/tasks/{task.TaskId}/assignee", new AssignTaskRequest(application.StudentId));
        Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);

        var taskDetailsRes = await creator.GetAsync($"/api/v1/tasks/{task.TaskId}");
        Assert.Equal(HttpStatusCode.OK, taskDetailsRes.StatusCode);
        var taskDetails = await GetDataAsync<ProjectTaskDto>(taskDetailsRes);
        Assert.NotNull(taskDetails);
        Assert.Equal(application.StudentId, taskDetails.AssignedStudentId);

        var removeMember = await creator.DeleteAsync($"/api/v1/projects/{project.ProjectId}/members/{application.StudentId}");
        Assert.Equal(HttpStatusCode.NoContent, removeMember.StatusCode);

        var afterRemovalRes = await creator.GetAsync($"/api/v1/tasks/{task.TaskId}");
        Assert.Equal(HttpStatusCode.OK, afterRemovalRes.StatusCode);
        var afterRemoval = await GetDataAsync<ProjectTaskDto>(afterRemovalRes);
        Assert.NotNull(afterRemoval);
        Assert.Null(afterRemoval.AssignedStudentId);

        var removedMemberTaskAccess = await applicant.GetAsync($"/api/v1/tasks/{task.TaskId}");
        Assert.Equal(HttpStatusCode.Forbidden, removedMemberTaskAccess.StatusCode);

        var deleteTask = await creator.DeleteAsync($"/api/v1/tasks/{task.TaskId}");
        Assert.Equal(HttpStatusCode.NoContent, deleteTask.StatusCode);
        var deletedTaskRead = await creator.GetAsync($"/api/v1/tasks/{task.TaskId}");
        Assert.Equal(HttpStatusCode.NotFound, deletedTaskRead.StatusCode);
    }

    [Fact]
    public async Task ProjectEndpoints_RequireAuthentication()
    {
        var response = await _anonymous.GetAsync("/api/v1/projects");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<HttpClient> RegisterClientAsync(string prefix)
    {
        var email = $"{prefix}_{Guid.NewGuid():N}@teamup.test";
        var request = new RegisterRequest(prefix, "Tester", email, "P@ssword123!", 2, factory.SeededFacultyId);
        var response = await _anonymous.PostAsJsonAsync("/api/v1/auth/register", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var envelope = await response.Content.ReadFromJsonAsync<BaseResponse<AuthResponse>>();
        Assert.NotNull(envelope);
        Assert.True(envelope.Success);
        Assert.NotNull(envelope.Data);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", envelope.Data.AccessToken);
        return client;
    }

    [Fact]
    public async Task GetMyApplication_ReturnsOwnApplication_ToApplicantOnly()
    {
        var creator = await RegisterClientAsync("mine-creator");
        var applicant = await RegisterClientAsync("mine-applicant");
        var outsider = await RegisterClientAsync("mine-outsider");

        var createProject = await creator.PostAsJsonAsync("/api/v1/projects", new CreateProjectRequest(
            "Mine Endpoint Project", "Integration test project", 3));
        Assert.Equal(HttpStatusCode.Created, createProject.StatusCode);
        var project = await GetDataAsync<ProjectDetailDto>(createProject);

        var beforeRes = await applicant.GetAsync($"/api/v1/projects/{project.ProjectId}/applications/mine");
        Assert.Equal(HttpStatusCode.OK, beforeRes.StatusCode);
        var before = await beforeRes.Content.ReadFromJsonAsync<BaseResponse<ProjectApplicationDto>>(JsonOptions);
        Assert.NotNull(before);
        Assert.True(before.Success);
        Assert.Null(before.Data);

        var apply = await applicant.PostAsJsonAsync($"/api/v1/projects/{project.ProjectId}/applications",
            new CreateProjectApplicationRequest("I can help."));
        Assert.Equal(HttpStatusCode.Created, apply.StatusCode);
        var application = await GetDataAsync<ProjectApplicationDto>(apply);

        var mine = await applicant.GetAsync($"/api/v1/projects/{project.ProjectId}/applications/mine");
        var mineData = await GetDataAsync<ProjectApplicationDto>(mine);
        Assert.Equal(application.ApplicationId, mineData.ApplicationId);
        Assert.Equal(TeamUp.Domain.Enums.ApplicationStatus.Pending, mineData.Status);

        var outsiderRes = await outsider.GetAsync($"/api/v1/projects/{project.ProjectId}/applications/mine");
        Assert.Equal(HttpStatusCode.OK, outsiderRes.StatusCode);
        var outsiderEnv = await outsiderRes.Content.ReadFromJsonAsync<BaseResponse<ProjectApplicationDto>>(JsonOptions);
        Assert.NotNull(outsiderEnv);
        Assert.Null(outsiderEnv.Data);

        var withdraw = await applicant.DeleteAsync($"/api/v1/projects/{project.ProjectId}/applications/{application.ApplicationId}");
        Assert.True(withdraw.IsSuccessStatusCode);
        var afterRes = await applicant.GetAsync($"/api/v1/projects/{project.ProjectId}/applications/mine");
        var after = await afterRes.Content.ReadFromJsonAsync<BaseResponse<ProjectApplicationDto>>(JsonOptions);
        Assert.NotNull(after);
        Assert.Null(after.Data);
    }

    [Fact]
    public async Task ProjectRequiredSkillsAndCandidateRecommendations_WorkEndToEndWithSixLevelsAndRequiredYears()
    {
        var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            factory.CreateToken(950, "admin_rec@teamup.test", "PlatformAdmin"));

        var creator = await RegisterClientAsync("rec-creator");
        var strongCandidate = await RegisterClientAsync("rec-expert");
        var juniorCandidate = await RegisterClientAsync("rec-elem");

        // Create a dedicated master skill so seeded students don't collide with ranking assertions.
        var skillRes = await admin.PostAsJsonAsync("/api/v1/skills",
            new CreateSkillRequest($"QuantumML_{Guid.NewGuid():N}", "AI", "Quantum ML pipelines"));
        Assert.Equal(HttpStatusCode.Created, skillRes.StatusCode);
        var skill = await GetDataAsync<SkillDto>(skillRes);

        var createProject = await creator.PostAsJsonAsync("/api/v1/projects",
            new CreateProjectRequest("Quantum Telemetry", "Recruiting squad for quantum ML", 4));
        Assert.Equal(HttpStatusCode.Created, createProject.StatusCode);
        var project = await GetDataAsync<ProjectDetailDto>(createProject);

        var upsertSkill = await creator.PutAsJsonAsync(
            $"/api/v1/projects/{project.ProjectId}/required-skills/{skill.SkillId}",
            new UpsertRequiredSkillRequest(ProficiencyLevel.Proficient, true, 2.0m),
            JsonOptions);
        Assert.Equal(HttpStatusCode.NoContent, upsertSkill.StatusCode);

        var reqSkillsRes = await creator.GetAsync($"/api/v1/projects/{project.ProjectId}/required-skills");
        Assert.Equal(HttpStatusCode.OK, reqSkillsRes.StatusCode);
        var reqSkills = await GetDataAsync<List<ProjectSkillDto>>(reqSkillsRes);
        var savedSkill = Assert.Single(reqSkills);
        Assert.Equal(ProficiencyLevel.Proficient, savedSkill.RequiredLevel);
        Assert.Equal(2.0m, savedSkill.RequiredYearsOfExperience);

        // Strong candidate claims Expert (3 yrs), junior claims Elementary (0.5 yrs).
        Assert.Equal(HttpStatusCode.OK, (await strongCandidate.PutAsJsonAsync(
            $"/api/v1/students/me/skills/{skill.SkillId}",
            new ClaimSkillRequest(ProficiencyLevel.Expert, 3.0m),
            JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await juniorCandidate.PutAsJsonAsync(
            $"/api/v1/students/me/skills/{skill.SkillId}",
            new ClaimSkillRequest(ProficiencyLevel.Elementary, 0.5m),
            JsonOptions)).StatusCode);

        // Non-creator is forbidden; unknown project returns 404.
        Assert.Equal(HttpStatusCode.Forbidden, (await strongCandidate.GetAsync($"/api/v1/projects/{project.ProjectId}/recommendations")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await creator.GetAsync("/api/v1/projects/999999/recommendations")).StatusCode);

        // Creator receives ranked candidates with expert ahead of elementary.
        var recRes = await creator.GetAsync($"/api/v1/projects/{project.ProjectId}/recommendations?maxResults=10&minMatchPercentage=1");
        Assert.Equal(HttpStatusCode.OK, recRes.StatusCode);
        var recs = await GetDataAsync<List<CandidateRecommendationDto>>(recRes);

        Assert.Equal(2, recs.Count);
        Assert.Equal("rec-expert", recs[0].FirstName);
        Assert.Equal(100, recs[0].MatchPercentage);
        Assert.Equal("rec-elem", recs[1].FirstName);
        Assert.True(recs[0].FinalScore > recs[1].FinalScore);
        Assert.Contains(skill.Name, recs[0].FilledGaps);
    }
}
