// Date: 2026-12-02
// Purpose: Integration and genuine SQLite-file concurrency tests covering project invitation lifecycle, pending count, cross-feature guards, and race-safe acceptance/cancellation.

using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TeamUp.Application.Gamification;
using TeamUp.Application.Projects;
using TeamUp.Application.Workspaces;
using TeamUp.Domain.Enums;
using TeamUp.Infrastructure.Persistence;

namespace TeamUp.IntegrationTests;

public class ProjectInvitationsTests(TeamUpApiFactory factory) : IClassFixture<TeamUpApiFactory>
{
    private readonly ApiHelper _api = new(factory);

    [Fact]
    public async Task InvitationLifecycle_SendAcceptRejectCancelAndQueries_WorkEndToEnd()
    {
        var (ownerClient, ownerId, _, _) = await _api.RegisterAsync("invowner");
        var (student1Client, student1Id, _, _) = await _api.RegisterAsync("invstud1");
        var (student2Client, student2Id, _, _) = await _api.RegisterAsync("invstud2");

        var project = await _api.CreateProjectAsync(ownerClient, capacity: 3);

        // Send invitation to student1 with custom proposed role
        var sendRes = await ownerClient.PostAsJsonAsync(
            $"/api/v1/projects/{project.ProjectId}/invitations",
            new SendProjectInvitationRequest(student1Id, "We need your backend skills", "Backend Engineer", 10),
            ApiHelper.Json);
        Assert.Equal(HttpStatusCode.Created, sendRes.StatusCode);
        var inv1 = await ApiHelper.DataAsync<ProjectInvitationDto>(sendRes);
        Assert.Equal(InvitationStatus.Pending, inv1.Status);
        Assert.Equal("Backend Engineer", inv1.ProposedRole);
        Assert.NotNull(inv1.ExpiresAt);
        Assert.Equal(ownerId, inv1.SenderId);

        // Non-owner cannot view project invitations
        var forbiddenList = await student1Client.GetAsync($"/api/v1/projects/{project.ProjectId}/invitations");
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenList.StatusCode);

        // Owner views project invitations filtered by status (regression check for ORDER BY before Select)
        var ownerList = await ownerClient.GetAsync($"/api/v1/projects/{project.ProjectId}/invitations?status=Pending");
        Assert.Equal(HttpStatusCode.OK, ownerList.StatusCode);
        var ownerInvs = await ApiHelper.DataAsync<List<ProjectInvitationDto>>(ownerList);
        Assert.Single(ownerInvs);
        Assert.Equal("Backend Engineer", ownerInvs[0].ProposedRole);

        // Student1 views own invitations + pending-count endpoint + dashboard/project workspace
        var countRes = await student1Client.GetAsync("/api/v1/invitations/mine/pending-count");
        Assert.Equal(HttpStatusCode.OK, countRes.StatusCode);
        Assert.Equal(1, await ApiHelper.DataAsync<int>(countRes));

        var myList = await student1Client.GetAsync("/api/v1/invitations/mine?status=Pending");
        Assert.Equal(HttpStatusCode.OK, myList.StatusCode);
        var myInvs = await ApiHelper.DataAsync<List<ProjectInvitationDto>>(myList);
        Assert.Single(myInvs);

        var dashRes = await student1Client.GetAsync("/api/v1/dashboard/student");
        Assert.Equal(HttpStatusCode.OK, dashRes.StatusCode);
        var dash = await ApiHelper.DataAsync<StudentDashboardDto>(dashRes);
        Assert.Equal(1, dash.PendingInvitationsCount);
        Assert.Single(dash.PendingInvitations!);

        var inviteeWsRes = await student1Client.GetAsync($"/api/v1/projects/{project.ProjectId}/workspace");
        var inviteeWs = await ApiHelper.DataAsync<ProjectWorkspaceDto>(inviteeWsRes);
        Assert.NotNull(inviteeWs.MyInvitation);
        Assert.Equal(inv1.InvitationId, inviteeWs.MyInvitation!.InvitationId);

        var ownerWsRes = await ownerClient.GetAsync($"/api/v1/projects/{project.ProjectId}/workspace");
        var ownerWs = await ApiHelper.DataAsync<ProjectWorkspaceDto>(ownerWsRes);
        Assert.Equal(1, ownerWs.PendingInvitationCount);
        Assert.Single(ownerWs.Invitations!);

        // Student1 cannot submit duplicate application while invited
        var dupApplyRes = await student1Client.PostAsJsonAsync(
            $"/api/v1/projects/{project.ProjectId}/applications",
            new CreateProjectApplicationRequest("Trying to apply too"),
            ApiHelper.Json);
        Assert.Equal(HttpStatusCode.Conflict, dupApplyRes.StatusCode);

        // Student1 received dedicated ProjectInvitation notification
        var s1NotifsRes = await student1Client.GetAsync("/api/v1/notifications");
        Assert.Equal(HttpStatusCode.OK, s1NotifsRes.StatusCode);
        var s1Notifs = await ApiHelper.DataAsync<List<NotificationDto>>(s1NotifsRes);
        Assert.Contains(s1Notifs, n => n.Title == "New Project Invitation" && n.Type == NotificationType.ProjectInvitation);

        // Student1 accepts invitation -> membership carries ProposedRole
        var acceptRes = await student1Client.PostAsync($"/api/v1/invitations/{inv1.InvitationId}/accept", null);
        Assert.Equal(HttpStatusCode.OK, acceptRes.StatusCode);
        var accepted = await ApiHelper.DataAsync<ProjectInvitationDto>(acceptRes);
        Assert.Equal(InvitationStatus.Accepted, accepted.Status);
        Assert.NotNull(accepted.RespondedAt);

        var membersRes = await ownerClient.GetAsync($"/api/v1/projects/{project.ProjectId}/members");
        var members = await ApiHelper.DataAsync<List<ProjectMemberDto>>(membersRes);
        Assert.Equal(2, members.Count);
        Assert.Contains(members, m => m.StudentId == student1Id && m.Role == "Backend Engineer");

        // Owner notified of acceptance with ProjectInvitation type
        var ownerNotifsRes = await ownerClient.GetAsync("/api/v1/notifications");
        var ownerNotifs = await ApiHelper.DataAsync<List<NotificationDto>>(ownerNotifsRes);
        Assert.Contains(ownerNotifs, n => n.Title == "Project Invitation Accepted" && n.Type == NotificationType.ProjectInvitation);

        // Send invitation to student2 and reject
        var send2Res = await ownerClient.PostAsJsonAsync(
            $"/api/v1/projects/{project.ProjectId}/invitations",
            new SendProjectInvitationRequest(student2Id, "Join us!"),
            ApiHelper.Json);
        var inv2 = await ApiHelper.DataAsync<ProjectInvitationDto>(send2Res);

        var rejectRes = await student2Client.PostAsync($"/api/v1/invitations/{inv2.InvitationId}/reject", null);
        Assert.Equal(HttpStatusCode.OK, rejectRes.StatusCode);
        var rejected = await ApiHelper.DataAsync<ProjectInvitationDto>(rejectRes);
        Assert.Equal(InvitationStatus.Rejected, rejected.Status);

        // Re-invite student2 and cancel by owner -> notifies student2
        var send3Res = await ownerClient.PostAsJsonAsync(
            $"/api/v1/projects/{project.ProjectId}/invitations",
            new SendProjectInvitationRequest(student2Id, "Retry"),
            ApiHelper.Json);
        var inv3 = await ApiHelper.DataAsync<ProjectInvitationDto>(send3Res);

        var cancelRes = await ownerClient.DeleteAsync($"/api/v1/projects/{project.ProjectId}/invitations/{inv3.InvitationId}");
        Assert.Equal(HttpStatusCode.OK, cancelRes.StatusCode);
        var cancelled = await ApiHelper.DataAsync<ProjectInvitationDto>(cancelRes);
        Assert.Equal(InvitationStatus.Cancelled, cancelled.Status);

        var s2NotifsRes = await student2Client.GetAsync("/api/v1/notifications");
        var s2Notifs = await ApiHelper.DataAsync<List<NotificationDto>>(s2NotifsRes);
        Assert.Contains(s2Notifs, n => n.Title == "Project Invitation Cancelled" && n.Type == NotificationType.ProjectInvitation);
    }
}

public class ProjectInvitationConcurrencyTests(FileDbApiFactory factory) : IClassFixture<FileDbApiFactory>
{
    private readonly ApiHelper _api = new(factory);

    [Fact]
    public async Task BulkInvite_ShrinkGuard_AndConcurrentAcceptance_NeverExceedsMaxTeamSize()
    {
        var (ownerClient, _, _, _) = await _api.RegisterAsync("bulkow");
        var (s1Client, s1Id, _, _) = await _api.RegisterAsync("concs1");
        var (s2Client, s2Id, _, _) = await _api.RegisterAsync("concs2");

        // Capacity = 2 (1 owner + 1 open seat)
        var project = await _api.CreateProjectAsync(ownerClient, capacity: 2);

        // Bulk invite 2 students when only 1 seat is open -> rejected
        var bulkOverCap = await ownerClient.PostAsJsonAsync(
            $"/api/v1/projects/{project.ProjectId}/invitations/bulk",
            new BulkSendProjectInvitationRequest([s1Id, s2Id], "Bulk"),
            ApiHelper.Json);
        Assert.Equal(HttpStatusCode.Conflict, bulkOverCap.StatusCode);

        // Increase capacity to 3 and bulk invite both
        var patchCap = await ownerClient.PatchAsJsonAsync(
            $"/api/v1/projects/{project.ProjectId}",
            new UpdateProjectRequest(null, null, null, 3),
            ApiHelper.Json);
        Assert.Equal(HttpStatusCode.OK, patchCap.StatusCode);

        var bulkOk = await ownerClient.PostAsJsonAsync(
            $"/api/v1/projects/{project.ProjectId}/invitations/bulk",
            new BulkSendProjectInvitationRequest([s1Id, s2Id], "Bulk invite", "Engineer"),
            ApiHelper.Json);
        Assert.Equal(HttpStatusCode.Created, bulkOk.StatusCode);
        var bulkInvs = await ApiHelper.DataAsync<List<ProjectInvitationDto>>(bulkOk);
        Assert.Equal(2, bulkInvs.Count);

        // API now refuses shrinking MaxTeamSize below members (1) + active pending invitations (2)
        var shrinkCap = await ownerClient.PatchAsJsonAsync(
            $"/api/v1/projects/{project.ProjectId}",
            new UpdateProjectRequest(null, null, null, 2),
            ApiHelper.Json);
        Assert.Equal(HttpStatusCode.Conflict, shrinkCap.StatusCode);

        // Simulate a tight 1-seat ceiling directly in DB to verify AcceptInvitationAsync defense-in-depth serialization.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Projects
                .Where(p => p.ProjectId == project.ProjectId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.MaxTeamSize, 2));
        }

        var invS1 = bulkInvs.First(i => i.StudentId == s1Id);
        var invS2 = bulkInvs.First(i => i.StudentId == s2Id);

        var responses = await Task.WhenAll(
            s1Client.PostAsync($"/api/v1/invitations/{invS1.InvitationId}/accept", null),
            s2Client.PostAsync($"/api/v1/invitations/{invS2.InvitationId}/accept", null));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        var membersRes = await ownerClient.GetAsync($"/api/v1/projects/{project.ProjectId}/members");
        var members = await ApiHelper.DataAsync<List<ProjectMemberDto>>(membersRes);
        Assert.Equal(2, members.Count);
    }

    [Fact]
    public async Task ConcurrentAcceptAndCancel_ExactlyOneWins_WithoutDeadlock()
    {
        var (ownerClient, _, _, _) = await _api.RegisterAsync("raceow");
        var (studentClient, studentId, _, _) = await _api.RegisterAsync("racest");
        var project = await _api.CreateProjectAsync(ownerClient, capacity: 3);

        var sendRes = await ownerClient.PostAsJsonAsync(
            $"/api/v1/projects/{project.ProjectId}/invitations",
            new SendProjectInvitationRequest(studentId, "Race test"),
            ApiHelper.Json);
        Assert.Equal(HttpStatusCode.Created, sendRes.StatusCode);
        var inv = await ApiHelper.DataAsync<ProjectInvitationDto>(sendRes);

        var responses = await Task.WhenAll(
            studentClient.PostAsync($"/api/v1/invitations/{inv.InvitationId}/accept", null),
            ownerClient.DeleteAsync($"/api/v1/projects/{project.ProjectId}/invitations/{inv.InvitationId}"));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }
}
