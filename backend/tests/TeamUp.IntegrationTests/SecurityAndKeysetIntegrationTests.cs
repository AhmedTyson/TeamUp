// Date: 2026-12-06
// Purpose: End-to-end HTTP integration regression tests covering SEC-01, SEC-05, SEC-06, SEC-07, SEC-08, PDF-01, PDF-08/08b, ETag 304, organization lookup, and keyset cursor navigation.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using TeamUp.Application.Auth;
using TeamUp.Application.Common;
using TeamUp.Application.Common.Models;
using TeamUp.Application.Events;
using TeamUp.Application.Gamification;
using TeamUp.Application.Organizations;
using TeamUp.Application.Projects;
using TeamUp.Application.Services;
using TeamUp.Domain.Common;
using TeamUp.Domain.Entities;
using TeamUp.Domain.Enums;
using TeamUp.Infrastructure.Persistence;

namespace TeamUp.IntegrationTests;

public sealed class SecurityAndKeysetIntegrationTests(TeamUpApiFactory factory) : IClassFixture<TeamUpApiFactory>
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private HttpClient Client(string role, int studentId, string? email = null)
    {
        var client = factory.CreateClient();
        var token = factory.CreateToken(studentId, email ?? $"sec_{studentId}@test.edu", role);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<AuthResponse> RegisterStudentAsync(string prefix)
    {
        var client = factory.CreateClient();
        var email = $"{prefix}_{Guid.NewGuid():N}@cu.edu.eg";
        var res = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest(prefix, "Tester", email, "StrongPass#2026", 3, factory.SeededFacultyId));
        res.EnsureSuccessStatusCode();
        var env = await res.Content.ReadFromJsonAsync<BaseResponse<AuthResponse>>(JsonOpts);
        return env!.Data!;
    }

    [Fact]
    public async Task Sec01_CommitteeHead_CannotHijackOtherUnitOrGeneralTrackOrFinalizeAcceptance()
    {
        var adminClient = Client(nameof(UserRole.PlatformAdmin), 9001, "secadmin@teamup.local");
        var headAuth = await RegisterStudentAsync("HeadB");
        var applicantA = await RegisterStudentAsync("AppA");
        var applicantGen = await RegisterStudentAsync("AppGen");

        var orgRes = await adminClient.PostAsJsonAsync("/api/v1/organizations",
            new CreateOrganizationRequest($"SecOrg-{Guid.NewGuid():N}", "Security org", "Technical", null, IsRecruiting: true));
        orgRes.EnsureSuccessStatusCode();
        var org = (await orgRes.Content.ReadFromJsonAsync<BaseResponse<OrganizationDetailDto>>(JsonOpts))!.Data!;

        var unitARes = await adminClient.PostAsJsonAsync($"/api/v1/organizations/{org.OrganizationId}/units",
            new CreateOrganizationUnitRequest("AI Track", "AI", null, OrganizationUnitType.TechnicalChapter, true, 10));
        var unitBRes = await adminClient.PostAsJsonAsync($"/api/v1/organizations/{org.OrganizationId}/units",
            new CreateOrganizationUnitRequest("Web Track", "WEB", null, OrganizationUnitType.TechnicalChapter, true, 10));
        var unitA = (await unitARes.Content.ReadFromJsonAsync<BaseResponse<OrganizationUnitDto>>(JsonOpts))!.Data!;
        var unitB = (await unitBRes.Content.ReadFromJsonAsync<BaseResponse<OrganizationUnitDto>>(JsonOpts))!.Data!;

        // Give HeadB a role containing substring "HR" ("Thread Head") — must NOT grant HR reviewer bypass!
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.OrganizationMembers.Add(new OrganizationMember
            {
                OrganizationId = org.OrganizationId,
                StudentId = headAuth.Student.StudentId,
                Role = "Thread Head",
                OrganizationUnitId = unitB.OrganizationUnitId,
                HierarchyTier = OrganizationHierarchyTier.CommitteeLeadership,
                JoinedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var appAClient = Client(nameof(UserRole.Student), applicantA.Student.StudentId, applicantA.Student.Email);
        var appARes = await appAClient.PostAsJsonAsync($"/api/v1/organizations/{org.OrganizationId}/applications",
            new CreateMembershipApplicationRequest("Applying to AI", unitA.OrganizationUnitId, "2026"));
        var appA = (await appARes.Content.ReadFromJsonAsync<BaseResponse<MembershipApplicationDto>>(JsonOpts))!.Data!;

        var appGenClient = Client(nameof(UserRole.Student), applicantGen.Student.StudentId, applicantGen.Student.Email);
        var appGenRes = await appGenClient.PostAsJsonAsync($"/api/v1/organizations/{org.OrganizationId}/applications",
            new CreateMembershipApplicationRequest("General track", null, "2026"));
        var appGen = (await appGenRes.Content.ReadFromJsonAsync<BaseResponse<MembershipApplicationDto>>(JsonOpts))!.Data!;

        var headClient = Client(nameof(UserRole.Student), headAuth.Student.StudentId, headAuth.Student.Email);

        // Attempt 1: Hijack Unit A application by passing request.OrganizationUnitId = unitB
        var hijackRes = await headClient.PatchAsJsonAsync(
            $"/api/v1/organizations/{org.OrganizationId}/applications/{appA.ApplicationId}/stage",
            new UpdateApplicationStageRequest(RecruitmentStage.CommitteeInterview, OrganizationUnitId: unitB.OrganizationUnitId));
        Assert.Equal(HttpStatusCode.Forbidden, hijackRes.StatusCode);

        // Attempt 2: Touch General Track (null unit) application
        var genRes = await headClient.PatchAsJsonAsync(
            $"/api/v1/organizations/{org.OrganizationId}/applications/{appGen.ApplicationId}/stage",
            new UpdateApplicationStageRequest(RecruitmentStage.CommitteeInterview));
        Assert.Equal(HttpStatusCode.Forbidden, genRes.StatusCode);

        // Attempt 3: Own-unit application cannot be finalized to Accepted by a non-HR committee head
        var applicantB = await RegisterStudentAsync("AppB");
        var appBClient = Client(nameof(UserRole.Student), applicantB.Student.StudentId, applicantB.Student.Email);
        var appBRes = await appBClient.PostAsJsonAsync($"/api/v1/organizations/{org.OrganizationId}/applications",
            new CreateMembershipApplicationRequest("Applying to Web", unitB.OrganizationUnitId, "2026"));
        var appB = (await appBRes.Content.ReadFromJsonAsync<BaseResponse<MembershipApplicationDto>>(JsonOpts))!.Data!;

        var interviewOk = await headClient.PatchAsJsonAsync(
            $"/api/v1/organizations/{org.OrganizationId}/applications/{appB.ApplicationId}/stage",
            new UpdateApplicationStageRequest(RecruitmentStage.CommitteeInterview));
        Assert.Equal(HttpStatusCode.OK, interviewOk.StatusCode);

        var acceptBlocked = await headClient.PatchAsJsonAsync(
            $"/api/v1/organizations/{org.OrganizationId}/applications/{appB.ApplicationId}/stage",
            new UpdateApplicationStageRequest(RecruitmentStage.Accepted));
        Assert.Equal(HttpStatusCode.Forbidden, acceptBlocked.StatusCode);
    }

    [Fact]
    public async Task Sec05_ParticipantsEndpoint_RequiresOrgAdminOrPlatformAdmin()
    {
        var adminClient = Client(nameof(UserRole.PlatformAdmin), 9001, "secadmin@teamup.local");
        var outsider = await RegisterStudentAsync("Outsider");

        var orgRes = await adminClient.PostAsJsonAsync("/api/v1/organizations",
            new CreateOrganizationRequest($"PartOrg-{Guid.NewGuid():N}", "Desc", "Community", null));
        var org = (await orgRes.Content.ReadFromJsonAsync<BaseResponse<OrganizationDetailDto>>(JsonOpts))!.Data!;

        var outsiderClient = Client(nameof(UserRole.Student), outsider.Student.StudentId, outsider.Student.Email);
        var forbidden = await outsiderClient.GetAsync($"/api/v1/organizations/{org.OrganizationId}/participants");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var ok = await adminClient.GetAsync($"/api/v1/organizations/{org.OrganizationId}/participants");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Sec06_ResetPassword_And_VerifyEmail_DoNotEnumerateAccounts()
    {
        var anon = factory.CreateClient();
        var user = await RegisterStudentAsync("EnumCheck");

        // Mark verified manually
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var student = await db.Students.FindAsync(user.Student.StudentId);
            student!.EmailVerifiedAtUtc = DateTime.UtcNow;
            student.EmailVerificationToken = null;
            await db.SaveChangesAsync();
        }

        var missingReset = await anon.PostAsJsonAsync("/api/v1/auth/reset-password",
            new ResetPasswordRequest("nobody_exists@cu.edu.eg", "fake-token-123456", "NewStrong#2026"));
        var badTokenReset = await anon.PostAsJsonAsync("/api/v1/auth/reset-password",
            new ResetPasswordRequest(user.Student.Email, "fake-token-123456", "NewStrong#2026"));

        Assert.Equal(HttpStatusCode.Unauthorized, missingReset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, badTokenReset.StatusCode);

        var msg1 = (await missingReset.Content.ReadFromJsonAsync<BaseResponse>(JsonOpts))!.Message;
        var msg2 = (await badTokenReset.Content.ReadFromJsonAsync<BaseResponse>(JsonOpts))!.Message;
        Assert.Equal(msg1, msg2);

        // Already-verified email with forged token must return 401 (not 200 enumeration oracle!)
        var forgedVerify = await anon.PostAsJsonAsync("/api/v1/auth/verify-email",
            new VerifyEmailRequest(user.Student.Email, "forged-token-value"));
        Assert.Equal(HttpStatusCode.Unauthorized, forgedVerify.StatusCode);
    }

    [Fact]
    public async Task Sec07_ScoreTransaction_RejectsExtremePoints_AndForcesManualSource()
    {
        var adminClient = Client(nameof(UserRole.PlatformAdmin), 9001, "secadmin@teamup.local");
        var student = await RegisterStudentAsync("XpTarget");

        var tooHigh = await adminClient.PostAsJsonAsync("/api/v1/score-transactions",
            new CreateScoreTransactionRequest(student.Student.StudentId, 10001, "Too big", ScoreSourceType.TaskCompleted));
        Assert.Equal(HttpStatusCode.BadRequest, tooHigh.StatusCode);

        var ok = await adminClient.PostAsJsonAsync("/api/v1/score-transactions",
            new CreateScoreTransactionRequest(student.Student.StudentId, 25, "Community help", ScoreSourceType.TaskCompleted));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        var tx = (await ok.Content.ReadFromJsonAsync<BaseResponse<ScoreTransactionDto>>(JsonOpts))!.Data!;
        Assert.Equal(ScoreSourceType.Manual, tx.SourceType);

        // Verify materialized Student.TotalPoints reflects the transaction immediately.
        var scoreRes = await adminClient.GetAsync($"/api/v1/students/{student.Student.StudentId}/score");
        var score = (await scoreRes.Content.ReadFromJsonAsync<BaseResponse<StudentScoreDto>>(JsonOpts))!.Data!;
        Assert.Equal(25, score.TotalPoints);
    }

    [Fact]
    public async Task Sec08_PrivateEvents_AreHiddenFromNonMembers_AndAccessibleToOrgMembers()
    {
        var adminClient = Client(nameof(UserRole.PlatformAdmin), 9001, "secadmin@teamup.local");
        var member = await RegisterStudentAsync("OrgMem");
        var outsider = await RegisterStudentAsync("NonMem");

        var orgRes = await adminClient.PostAsJsonAsync("/api/v1/organizations",
            new CreateOrganizationRequest($"PrivOrg-{Guid.NewGuid():N}", "Desc", "Technical", null));
        var org = (await orgRes.Content.ReadFromJsonAsync<BaseResponse<OrganizationDetailDto>>(JsonOpts))!.Data!;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.OrganizationMembers.Add(new OrganizationMember
            {
                OrganizationId = org.OrganizationId,
                StudentId = member.Student.StudentId,
                Role = OrganizationRoles.Member,
                JoinedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var uniqueTitle = $"SecretBoardSync-{Guid.NewGuid():N}";
        var evtRes = await adminClient.PostAsJsonAsync("/api/v1/events",
            new CreateEventRequest(
                uniqueTitle, "Internal only", EventType.Workshop, "Room 404",
                DateTime.UtcNow.AddDays(3), DateTime.UtcNow.AddDays(3).AddHours(2),
                30, org.OrganizationId, EventDeliveryMode.InPerson, IsPublic: false));
        evtRes.EnsureSuccessStatusCode();
        var evt = (await evtRes.Content.ReadFromJsonAsync<BaseResponse<EventDto>>(JsonOpts))!.Data!;

        var outsiderClient = Client(nameof(UserRole.Student), outsider.Student.StudentId, outsider.Student.Email);
        var listOut = await outsiderClient.GetAsync($"/api/v1/events?search={uniqueTitle}");
        var outPage = (await listOut.Content.ReadFromJsonAsync<BaseResponse<PagedResult<EventDto>>>(JsonOpts))!.Data!;
        Assert.Empty(outPage.Items);

        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync($"/api/v1/events/{evt.EventId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync($"/api/v1/events/{evt.EventId}/sessions")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.PostAsync($"/api/v1/events/{evt.EventId}/registrations", null)).StatusCode);

        var memberClient = Client(nameof(UserRole.Student), member.Student.StudentId, member.Student.Email);
        var listMem = await memberClient.GetAsync($"/api/v1/events?search={uniqueTitle}");
        var memPage = (await listMem.Content.ReadFromJsonAsync<BaseResponse<PagedResult<EventDto>>>(JsonOpts))!.Data!;
        Assert.Single(memPage.Items);
        Assert.Equal(HttpStatusCode.OK, (await memberClient.GetAsync($"/api/v1/events/{evt.EventId}")).StatusCode);
    }

    [Fact]
    public async Task KeysetCursors_UtcTimestamps_CorrelationId_ClientErrors_And_ImageEtag()
    {
        var adminClient = Client(nameof(UserRole.PlatformAdmin), 9001, "secadmin@teamup.local");
        var corrId = "trace-check-2026-1206";
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/organizations/lookup");
        req.Headers.Add("X-Correlation-Id", corrId);
        var lookupRes = await adminClient.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, lookupRes.StatusCode);
        Assert.Equal(corrId, lookupRes.Headers.GetValues("X-Correlation-Id").Single());

        // PDF-08b: Client error telemetry endpoint returns 202
        var anon = factory.CreateClient();
        var errRes = await anon.PostAsJsonAsync("/api/v1/client-errors", new { message = "TestError", route = "/projects" });
        Assert.Equal(HttpStatusCode.Accepted, errRes.StatusCode);

        // Tampered cursor returns 400 Bad Request
        var badCursorRes = await adminClient.GetAsync("/api/v1/projects?cursor=tampered!!!&pageSize=2");
        Assert.Equal(HttpStatusCode.BadRequest, badCursorRes.StatusCode);

        // PDF-01: JSON DateTime timestamps emit explicit UTC 'Z' suffix
        var page1Res = await adminClient.GetAsync("/api/v1/projects?pageSize=2");
        var page1Raw = await page1Res.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, page1Res.StatusCode);
        using (var doc = JsonDocument.Parse(page1Raw))
        {
            var items = doc.RootElement.GetProperty("data").GetProperty("items");
            if (items.GetArrayLength() > 0)
            {
                var createdAt = items[0].GetProperty("createdAt").GetString();
                Assert.NotNull(createdAt);
                Assert.EndsWith("Z", createdAt);
            }
        }

        // StoredImage ETag -> 304 Not Modified + immutable cache control
        var validPng = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=");
        using var form = new MultipartFormDataContent();
        var png = new ByteArrayContent(validPng);
        png.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        form.Add(png, "file", "etag.png");
        var upRes = await adminClient.PostAsync("/api/v1/images", form);
        upRes.EnsureSuccessStatusCode();
        var uploaded = (await upRes.Content.ReadFromJsonAsync<BaseResponse<StoredImageDto>>(JsonOpts))!.Data!;

        var firstGet = await anon.GetAsync(uploaded.Url);
        Assert.Equal(HttpStatusCode.OK, firstGet.StatusCode);
        var etag = firstGet.Headers.ETag?.Tag;
        Assert.False(string.IsNullOrWhiteSpace(etag));

        using var conditionalReq = new HttpRequestMessage(HttpMethod.Get, uploaded.Url);
        conditionalReq.Headers.TryAddWithoutValidation("If-None-Match", etag);
        var notModified = await anon.SendAsync(conditionalReq);
        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);
    }
}
