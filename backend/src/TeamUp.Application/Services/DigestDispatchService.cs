// Date: 2026-11-24
// Purpose: Editorial digest compiler rendering Leaderboard + Campus News and Freelancer-style Project Match emails with strict opt-in filtering.

using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeamUp.Application.Common.Interfaces;
using TeamUp.Application.Common.Security;
using TeamUp.Application.Gamification;
using TeamUp.Application.Projects;

namespace TeamUp.Application.Services;

public sealed class DigestDispatchService(
    IAppDbContext db,
    IGamificationService gamification,
    IProjectRecommendationService recommendations,
    ITemplateRenderer templateRenderer,
    IEmailSender emailSender,
    IOptions<EmailOptions> emailOptions,
    IOptions<GamificationOptions> gamificationOptions,
    TimeProvider? timeProvider = null) : IDigestDispatchService
{
    private readonly EmailOptions _email = emailOptions.Value;
    private readonly int _leaderboardSize = gamificationOptions.Value.DigestLeaderboardSize > 0
        ? gamificationOptions.Value.DigestLeaderboardSize
        : 10;
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    #region Leaderboard Digest

    public async Task<DigestDispatchResultDto> DispatchLeaderboardDigestAsync(
        LeaderboardDigestRequest request,
        CancellationToken ct = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var baseUrl = NormalizeBaseUrl(_email.FrontendBaseUrl);
        var periodLabel = string.IsNullOrWhiteSpace(request.PeriodLabel)
            ? $"WEEKLY CAMPUS DIGEST · {now:MMM dd, yyyy}".ToUpperInvariant()
            : request.PeriodLabel.Trim();
        // SEC-24: Bound editorial digest header length.
        if (periodLabel.Length > 120)
            periodLabel = periodLabel[..120];
        var issueNumber = $"ISSUE {now:yyyyMMdd}";

        // Use materialized indexed Student.TotalPoints instead of grouping the full ScoreTransaction ledger in RAM.
        var topRows = await db.Students
            .AsNoTracking()
            .OrderByDescending(s => s.TotalPoints)
            .ThenBy(s => s.StudentId)
            .Take(_leaderboardSize)
            .Select(s => new
            {
                s.StudentId,
                s.FirstName,
                s.LastName,
                FacultyCode = s.Faculty != null ? s.Faculty.Code : "IND",
                s.TotalPoints
            })
            .ToListAsync(ct);

        var leaderboardEntries = topRows
            .Select((s, idx) =>
            {
                var xp = (int)Math.Clamp(s.TotalPoints, int.MinValue, int.MaxValue);
                var metrics = gamification.CalculateLevelMetrics(s.StudentId, xp);
                return new LeaderboardDigestEntry(idx + 1, $"{s.FirstName} {s.LastName}".Trim(), s.FacultyCode, xp, metrics.Level);
            })
            .ToList();

        var leaderboardRowsHtml = DigestHtmlBuilder.BuildLeaderboardRowsHtml(leaderboardEntries);
        // SEC-24: Cap editorial news cards at 10 items with bounded field lengths.
        var newsItems = request.NewsItems is { Count: > 0 }
            ? request.NewsItems
                .Take(10)
                .Select(n => new CampusNewsItem(
                    TrimMax(n.Category, 80),
                    TrimMax(n.Headline, 160),
                    TrimMax(n.Summary, 600)))
                .ToArray()
            : new[]
            {
                new CampusNewsItem(
                    "PLATFORM · MATCHING ENGINE",
                    "Portfolio-to-Squad Recommendations Are Live",
                    "Claim verified skills and interests in Profile Studio to receive ranked recruiting project matches.")
            };
        var newsItemsHtml = DigestHtmlBuilder.BuildNewsItemsHtml(newsItems);

        var isTestMode = !string.IsNullOrWhiteSpace(request.TestRecipientEmail);
        var normalizedTestEmail = isTestMode ? request.TestRecipientEmail!.Trim().ToLowerInvariant() : null;

        var targets = new List<LeaderboardRecipientTarget>();
        if (isTestMode)
        {
            var testStudent = await db.Students.AsNoTracking()
                .Where(s => s.Email == normalizedTestEmail)
                .Select(s => new { s.StudentId, s.Email, s.FirstName, s.LastName, s.TotalPoints })
                .FirstOrDefaultAsync(ct);

            if (testStudent is not null)
            {
                var rank = await db.Students.AsNoTracking()
                    .CountAsync(s => s.TotalPoints > testStudent.TotalPoints
                        || (s.TotalPoints == testStudent.TotalPoints && s.StudentId < testStudent.StudentId), ct) + 1;
                var xp = (int)Math.Clamp(testStudent.TotalPoints, int.MinValue, int.MaxValue);
                var metrics = gamification.CalculateLevelMetrics(testStudent.StudentId, xp);
                targets.Add(new LeaderboardRecipientTarget(
                    testStudent.Email,
                    $"{testStudent.FirstName} {testStudent.LastName}".Trim(),
                    rank.ToString(CultureInfo.InvariantCulture),
                    xp.ToString("N0", CultureInfo.InvariantCulture),
                    metrics.Level.ToString(CultureInfo.InvariantCulture)));
            }
            else
            {
                targets.Add(new LeaderboardRecipientTarget(request.TestRecipientEmail!.Trim(), "TeamUp Administrator", "1", "0", "1"));
            }
        }
        else
        {
            var optedIn = await db.Students.AsNoTracking()
                .Where(s => s.EmailNotificationsEnabled && s.ReceiveLeaderboardDigests)
                .OrderByDescending(s => s.TotalPoints)
                .ThenBy(s => s.StudentId)
                .Select(s => new { s.StudentId, s.Email, s.FirstName, s.LastName, s.TotalPoints })
                .ToListAsync(ct);

            // Compute exact global rank map in a single lightweight ordered ID+TotalPoints pass only if needed.
            var globalOrderedIds = await db.Students.AsNoTracking()
                .OrderByDescending(s => s.TotalPoints)
                .ThenBy(s => s.StudentId)
                .Select(s => s.StudentId)
                .ToListAsync(ct);
            var rankById = new Dictionary<int, int>(globalOrderedIds.Count);
            for (var i = 0; i < globalOrderedIds.Count; i++)
                rankById[globalOrderedIds[i]] = i + 1;

            foreach (var s in optedIn.OrderBy(x => x.StudentId))
            {
                var xp = (int)Math.Clamp(s.TotalPoints, int.MinValue, int.MaxValue);
                var metrics = gamification.CalculateLevelMetrics(s.StudentId, xp);
                var rank = rankById.GetValueOrDefault(s.StudentId, 1);
                targets.Add(new LeaderboardRecipientTarget(
                    s.Email,
                    $"{s.FirstName} {s.LastName}".Trim(),
                    rank.ToString(CultureInfo.InvariantCulture),
                    xp.ToString("N0", CultureInfo.InvariantCulture),
                    metrics.Level.ToString(CultureInfo.InvariantCulture)));
            }
        }

        var fragments = new Dictionary<string, SafeHtmlFragment>
        {
            ["LeaderboardRowsHtml"] = leaderboardRowsHtml,
            ["NewsItemsHtml"] = newsItemsHtml
        };

        string? previewHtml = null;
        var sentCount = 0;

        foreach (var target in targets)
        {
            if (request.DryRun && previewHtml is not null)
                break;

            var html = await templateRenderer.RenderEmailAsync(
                "LeaderboardDigest.html",
                new Dictionary<string, string>
                {
                    ["IssueNumber"] = issueNumber,
                    ["PeriodLabel"] = periodLabel,
                    ["RecipientName"] = target.FullName,
                    ["MyRank"] = target.Rank,
                    ["MyXp"] = target.Xp,
                    ["MyLevel"] = target.Level,
                    ["LeaderboardUrl"] = $"{baseUrl}/leaderboard",
                    ["PreferencesUrl"] = $"{baseUrl}/profile/me"
                },
                fragments,
                ct);

            previewHtml ??= html;

            if (request.DryRun)
                continue;

            var plainText = $"TeamUp Campus Leaderboard & Dispatch ({periodLabel})\nRank: #{target.Rank} | {target.Xp} XP | Level {target.Level}\nView full standings: {baseUrl}/leaderboard";
            await emailSender.SendTemplatedEmailAsync(
                new EmailDispatchRequest(
                    target.Email,
                    $"TeamUp {periodLabel} — Top Standings & Campus News",
                    html,
                    plainText),
                ct);
            sentCount++;
        }

        if (previewHtml is null)
        {
            previewHtml = await templateRenderer.RenderEmailAsync(
                "LeaderboardDigest.html",
                new Dictionary<string, string>
                {
                    ["IssueNumber"] = issueNumber,
                    ["PeriodLabel"] = periodLabel,
                    ["RecipientName"] = "Preview Student",
                    ["MyRank"] = "1",
                    ["MyXp"] = "0",
                    ["MyLevel"] = "1",
                    ["LeaderboardUrl"] = $"{baseUrl}/leaderboard",
                    ["PreferencesUrl"] = $"{baseUrl}/profile/me"
                },
                fragments,
                ct);
        }

        return new DigestDispatchResultDto(
            DigestType: "LeaderboardDigest",
            DryRun: request.DryRun,
            IsTestMode: isTestMode,
            EligibleRecipientsCount: targets.Count,
            SentCount: sentCount,
            SkippedCount: 0,
            PreviewHtml: previewHtml);
    }

    #endregion

    #region Project Match Digest

    public async Task<DigestDispatchResultDto> DispatchProjectMatchDigestAsync(
        ProjectMatchDigestRequest request,
        CancellationToken ct = default)
    {
        var baseUrl = NormalizeBaseUrl(_email.FrontendBaseUrl);
        var maxMatches = Math.Clamp(request.MaxMatchesPerStudent, 1, 10);
        var minScore = Math.Clamp(request.MinMatchPercentage, 0, 100);
        var generatedDate = _time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd");
        var isTestMode = !string.IsNullOrWhiteSpace(request.TestRecipientEmail);

        var recipientsQuery = db.Students
            .AsNoTracking()
            .Select(s => new
            {
                s.StudentId,
                FullName = s.FirstName + " " + s.LastName,
                s.Email,
                s.EmailNotificationsEnabled,
                s.ReceiveProjectMatchEmails
            });

        var testRecipientEmailNormalized = isTestMode
            ? request.TestRecipientEmail!.Trim().ToLowerInvariant()
            : null;

        var recipients = isTestMode
            ? await recipientsQuery
                .Where(s => s.Email == testRecipientEmailNormalized)
                .Take(1)
                .ToListAsync(ct)
            : await recipientsQuery
                .Where(s => s.EmailNotificationsEnabled && s.ReceiveProjectMatchEmails)
                .OrderBy(s => s.StudentId)
                .ToListAsync(ct);

        var studentIds = recipients.Select(r => r.StudentId).ToArray();
        var skillsLookup = studentIds.Length == 0
            ? new Dictionary<int, List<string>>()
            : (await db.StudentSkills
                .AsNoTracking()
                .Where(ss => studentIds.Contains(ss.StudentId))
                .Select(ss => new { ss.StudentId, SkillName = ss.Skill.Name })
                .ToListAsync(ct))
                .GroupBy(x => x.StudentId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.SkillName).OrderBy(n => n).ToList());

        string? previewHtml = null;
        var sentCount = 0;
        var skippedCount = 0;

        // One batched recommendation pass for the whole recipient list (a constant number of queries)
        // instead of re-reading the same recruiting pool once per recipient.
        var matchesByStudent = await recommendations.GetRecommendedProjectsForStudentsAsync(
            studentIds,
            maxMatches,
            isTestMode ? 0 : minScore,
            ct);

        foreach (var recipient in recipients)
        {
            var matches = matchesByStudent.TryGetValue(recipient.StudentId, out var found)
                ? found
                : (IReadOnlyList<ProjectMatchRecommendationDto>)[];

            if (matches.Count == 0)
            {
                skippedCount++;
                continue;
            }

            if (request.DryRun && previewHtml is not null)
                continue;

            var skillsSummary = skillsLookup.TryGetValue(recipient.StudentId, out var owned) && owned.Count > 0
                ? string.Join(" · ", owned)
                : "General campus profile (add verified skills in Profile Studio to sharpen scores)";

            var cardsHtml = DigestHtmlBuilder.BuildMatchedProjectCardsHtml(matches, baseUrl);
            var html = await templateRenderer.RenderEmailAsync(
                "ProjectMatchDigest.html",
                new Dictionary<string, string>
                {
                    ["RecipientName"] = recipient.FullName.Trim(),
                    ["MatchCount"] = matches.Count.ToString(),
                    ["StudentSkillsSummary"] = skillsSummary,
                    ["GeneratedDate"] = generatedDate,
                    ["ProjectsUrl"] = $"{baseUrl}/projects",
                    ["PreferencesUrl"] = $"{baseUrl}/profile/me"
                },
                new Dictionary<string, SafeHtmlFragment>
                {
                    ["MatchedProjectCardsHtml"] = cardsHtml
                },
                ct);

            previewHtml ??= html;

            if (request.DryRun)
                continue;

            var plainText = $"{matches.Count} recruiting squads match your portfolio on TeamUp ({generatedDate}). Top match: {matches[0].Title} ({matches[0].MatchPercentage}%).";
            await emailSender.SendTemplatedEmailAsync(
                new EmailDispatchRequest(
                    recipient.Email,
                    $"TeamUp Squad Match: {matches.Count} recruiting project(s) fit your portfolio",
                    html,
                    plainText),
                ct);
            sentCount++;
        }

        if (previewHtml is null && isTestMode)
        {
            var fallbackRows = await db.Projects
                .AsNoTracking()
                .Where(p => p.Status == Domain.Enums.ProjectStatus.Recruiting)
                .OrderByDescending(p => p.CreatedAt)
                .Take(maxMatches)
                .Select(p => new
                {
                    p.ProjectId,
                    p.Title,
                    p.Description,
                    MemberCount = p.Members.Count(),
                    p.MaxTeamSize,
                    CreatorName = p.Creator.FirstName + " " + p.Creator.LastName,
                    UniversityName = p.Creator.Faculty != null
                        ? p.Creator.Faculty.University.Name
                        : (p.Creator.City != null && p.Creator.City != "" ? p.Creator.City + " Community" : "Egypt Open Community"),
                    FacultyCode = p.Creator.Faculty != null ? p.Creator.Faculty.Code : "IND"
                })
                .ToListAsync(ct);

            if (fallbackRows.Count > 0)
            {
                var fallbackProjectIds = fallbackRows.Select(p => p.ProjectId).ToArray();
                var requiredSkillsByProject = (await db.ProjectRequiredSkills
                        .AsNoTracking()
                        .Where(prs => fallbackProjectIds.Contains(prs.ProjectId))
                        .Select(prs => new { prs.ProjectId, SkillName = prs.Skill.Name })
                        .ToListAsync(ct))
                    .GroupBy(x => x.ProjectId)
                    .ToDictionary(
                        g => g.Key,
                        g => (IReadOnlyList<string>)g.Select(x => x.SkillName).OrderBy(n => n).ToList());

                var fallbackMatches = fallbackRows
                    .Select(p => new ProjectMatchRecommendationDto(
                        p.ProjectId,
                        p.Title,
                        p.Description,
                        0,
                        p.MemberCount,
                        p.MaxTeamSize,
                        Math.Max(p.MaxTeamSize - p.MemberCount, 0),
                        p.CreatorName,
                        p.UniversityName,
                        p.FacultyCode,
                        [],
                        requiredSkillsByProject.GetValueOrDefault(p.ProjectId, []),
                        []))
                    .ToList();

                var cardsHtml = DigestHtmlBuilder.BuildMatchedProjectCardsHtml(fallbackMatches, baseUrl);
                previewHtml = await templateRenderer.RenderEmailAsync(
                    "ProjectMatchDigest.html",
                    new Dictionary<string, string>
                    {
                        ["RecipientName"] = "TeamUp Administrator",
                        ["MatchCount"] = fallbackMatches.Count.ToString(),
                        ["StudentSkillsSummary"] = "No matched student portfolio · Preview of recruiting squads",
                        ["GeneratedDate"] = generatedDate,
                        ["ProjectsUrl"] = $"{baseUrl}/projects",
                        ["PreferencesUrl"] = $"{baseUrl}/profile/me"
                    },
                    new Dictionary<string, SafeHtmlFragment>
                    {
                        ["MatchedProjectCardsHtml"] = cardsHtml
                    },
                    ct);
            }
        }

        return new DigestDispatchResultDto(
            DigestType: "ProjectMatchDigest",
            DryRun: request.DryRun,
            IsTestMode: isTestMode,
            EligibleRecipientsCount: recipients.Count,
            SentCount: sentCount,
            SkippedCount: skippedCount,
            PreviewHtml: previewHtml);
    }

    #endregion

    #region Internal Models & Helpers

    private static string TrimMax(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLen ? trimmed : trimmed[..maxLen];
    }

    private static string NormalizeBaseUrl(string? url) =>
        string.IsNullOrWhiteSpace(url)
            ? "https://teamup-ieee.vercel.app"
            : url.Trim().TrimEnd('/');

    private sealed record LeaderboardRecipientTarget(
        string Email,
        string FullName,
        string Rank,
        string Xp,
        string Level);

    #endregion
}
