// Date: 2026-11-24
// Purpose: Deterministic bidirectional project/candidate recommendation engine (Student->Project 60/20/10/10 & Project->Candidate configurable 50/20/30 team compatibility) using the 6-level ProficiencyLevel scale.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeamUp.Application.Common;
using TeamUp.Application.Common.Exceptions;
using TeamUp.Application.Common.Interfaces;
using TeamUp.Application.Common.Security;
using TeamUp.Application.Projects;
using TeamUp.Domain.Enums;

namespace TeamUp.Application.Services;

public sealed class ProjectRecommendationService(
    IAppDbContext db,
    IOptions<RecommendationOptions>? recommendationOptions = null,
    TimeProvider? timeProvider = null) : IProjectRecommendationService
{
    private readonly RecommendationOptions _options = recommendationOptions?.Value ?? new RecommendationOptions();
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    #region Single-Student Recommendations

    public async Task<IReadOnlyList<ProjectMatchRecommendationDto>> GetRecommendedProjectsForStudentAsync(
        int studentId,
        int maxResults = 5,
        int minMatchPercentage = 1,
        CancellationToken ct = default)
    {
        var safeLimit = Math.Clamp(maxResults, 1, 20);
        var safeMinScore = Math.Clamp(minMatchPercentage, 0, 100);

        var studentSkillsList = await db.StudentSkills
            .AsNoTracking()
            .Where(ss => ss.StudentId == studentId)
            .Select(ss => new { ss.SkillId, ss.Skill.Name, ss.ProficiencyLevel })
            .ToListAsync(ct);

        var studentSkills = studentSkillsList.ToDictionary(
            x => x.SkillId,
            x => (x.Name, x.ProficiencyLevel));

        var studentInterests = await db.StudentInterests
            .AsNoTracking()
            .Where(si => si.StudentId == studentId)
            .Select(si => si.Interest)
            .ToListAsync(ct);

        var now = _time.GetUtcNow().UtcDateTime;
        var candidates = await db.Projects
            .AsNoTracking()
            .Where(p => p.Status == ProjectStatus.Recruiting
                && p.CreatorId != studentId
                && !p.Members.Any(m => m.StudentId == studentId)
                && p.Members.Count() < p.MaxTeamSize
                && !db.ProjectApplications.Any(a =>
                    a.ProjectId == p.ProjectId
                    && a.StudentId == studentId
                    && (a.Status == ApplicationStatus.Pending || a.Status == ApplicationStatus.Accepted))
                && !db.ProjectInvitations.Any(i =>
                    i.ProjectId == p.ProjectId
                    && i.StudentId == studentId
                    && i.Status == InvitationStatus.Pending
                    && (i.ExpiresAt == null || i.ExpiresAt > now)))
            .OrderByDescending(p => p.CreatedAt)
            .ThenByDescending(p => p.ProjectId)
            .Take(250)
            .Select(p => new
            {
                p.ProjectId,
                p.Title,
                p.Description,
                p.MaxTeamSize,
                CurrentMemberCount = p.Members.Count(),
                CreatorName = p.Creator.FirstName + " " + p.Creator.LastName,
                UniversityName = p.Creator.Faculty != null ? p.Creator.Faculty.University.Name : (p.Creator.City != null && p.Creator.City != "" ? p.Creator.City + " Community" : "Egypt Open Community"),
                FacultyCode = p.Creator.Faculty != null ? p.Creator.Faculty.Code : "IND",
                p.CreatedAt
            })
            .ToListAsync(ct);

        if (candidates.Count == 0)
            return [];

        var candidateIds = candidates.Select(c => c.ProjectId).ToArray();

        var requiredSkillsRows = await db.ProjectRequiredSkills
            .AsNoTracking()
            .Where(prs => candidateIds.Contains(prs.ProjectId))
            .Select(prs => new
            {
                prs.ProjectId,
                prs.SkillId,
                SkillName = prs.Skill.Name,
                prs.RequiredLevel,
                prs.IsMandatory
            })
            .ToListAsync(ct);

        var skillsByProject = requiredSkillsRows
            .GroupBy(r => r.ProjectId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<(int SkillId, string SkillName, ProficiencyLevel RequiredLevel, bool IsMandatory)>)g
                    .Select(x => (x.SkillId, x.SkillName, x.RequiredLevel, x.IsMandatory))
                    .ToList());

        var candidateRows = candidates
            .Select(c => new ProjectCandidateProjection(
                c.ProjectId, c.Title, c.Description, c.MaxTeamSize, c.CurrentMemberCount,
                c.CreatedAt, c.CreatorName, c.UniversityName, c.FacultyCode));

        return RankCandidates(candidateRows, studentSkills, studentInterests, skillsByProject, safeMinScore, safeLimit);
    }

    #endregion

    #region Batched Multi-Student Recommendations

    public async Task<IReadOnlyDictionary<int, IReadOnlyList<ProjectMatchRecommendationDto>>> GetRecommendedProjectsForStudentsAsync(
        IReadOnlyCollection<int> studentIds,
        int maxResults = 5,
        int minMatchPercentage = 1,
        CancellationToken ct = default)
    {
        var safeLimit = Math.Clamp(maxResults, 1, 20);
        var safeMinScore = Math.Clamp(minMatchPercentage, 0, 100);
        var result = new Dictionary<int, IReadOnlyList<ProjectMatchRecommendationDto>>();
        if (studentIds.Count == 0)
            return result;

        // One read of each recipient's portfolio, one read of the whole recruiting pool with its members,
        // applicants and required skills: O(pool) queries total instead of O(recipients).
        var skillsByStudent = (await db.StudentSkills
                .AsNoTracking()
                .Where(ss => studentIds.Contains(ss.StudentId))
                .Select(ss => new { ss.StudentId, ss.SkillId, ss.Skill.Name, ss.ProficiencyLevel })
                .ToListAsync(ct))
            .GroupBy(x => x.StudentId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyDictionary<int, (string SkillName, ProficiencyLevel Level)>)g
                    .ToDictionary(x => x.SkillId, x => (x.Name, x.ProficiencyLevel)));

        var interestsByStudent = (await db.StudentInterests
                .AsNoTracking()
                .Where(si => studentIds.Contains(si.StudentId))
                .Select(si => new { si.StudentId, si.Interest })
                .ToListAsync(ct))
            .GroupBy(x => x.StudentId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.Interest).ToList());

        var pool = await db.Projects
            .AsNoTracking()
            .Where(p => p.Status == ProjectStatus.Recruiting)
            .Select(p => new
            {
                p.ProjectId,
                p.Title,
                p.Description,
                p.MaxTeamSize,
                p.CreatorId,
                p.CreatedAt,
                CreatorName = p.Creator.FirstName + " " + p.Creator.LastName,
                UniversityName = p.Creator.Faculty != null ? p.Creator.Faculty.University.Name : (p.Creator.City != null && p.Creator.City != "" ? p.Creator.City + " Community" : "Egypt Open Community"),
                FacultyCode = p.Creator.Faculty != null ? p.Creator.Faculty.Code : "IND",
                MemberIds = p.Members.Select(m => m.StudentId).ToList()
            })
            .ToListAsync(ct);

        var poolIds = pool.Select(p => p.ProjectId).ToArray();

        var now = _time.GetUtcNow().UtcDateTime;
        var busyApplicantIds = (await db.ProjectApplications
                .AsNoTracking()
                .Where(a => poolIds.Contains(a.ProjectId)
                    && studentIds.Contains(a.StudentId)
                    && (a.Status == ApplicationStatus.Pending || a.Status == ApplicationStatus.Accepted))
                .Select(a => new { a.ProjectId, a.StudentId })
                .ToListAsync(ct))
            .GroupBy(x => x.ProjectId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.StudentId).ToHashSet());

        var pendingInvitedIds = (await db.ProjectInvitations
                .AsNoTracking()
                .Where(i => poolIds.Contains(i.ProjectId)
                    && studentIds.Contains(i.StudentId)
                    && i.Status == InvitationStatus.Pending
                    && (i.ExpiresAt == null || i.ExpiresAt > now))
                .Select(i => new { i.ProjectId, i.StudentId })
                .ToListAsync(ct))
            .GroupBy(x => x.ProjectId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.StudentId).ToHashSet());

        var skillsByProject = (await db.ProjectRequiredSkills
                .AsNoTracking()
                .Where(prs => poolIds.Contains(prs.ProjectId))
                .Select(prs => new
                {
                    prs.ProjectId,
                    prs.SkillId,
                    SkillName = prs.Skill.Name,
                    prs.RequiredLevel,
                    prs.IsMandatory
                })
                .ToListAsync(ct))
            .GroupBy(r => r.ProjectId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<(int SkillId, string SkillName, ProficiencyLevel RequiredLevel, bool IsMandatory)>)g
                    .Select(x => (x.SkillId, x.SkillName, x.RequiredLevel, x.IsMandatory))
                    .ToList());

        foreach (var studentId in studentIds.Distinct())
        {
            var studentSkills = skillsByStudent.GetValueOrDefault(studentId)
                ?? new Dictionary<int, (string SkillName, ProficiencyLevel Level)>();
            var studentInterests = interestsByStudent.GetValueOrDefault(studentId)
                ?? (IReadOnlyList<string>)[];

            var eligible = pool
                .Where(project =>
                    project.CreatorId != studentId
                    && !project.MemberIds.Contains(studentId)
                    && project.MemberIds.Count < project.MaxTeamSize
                    && !(busyApplicantIds.TryGetValue(project.ProjectId, out var applicants) && applicants.Contains(studentId))
                    && !(pendingInvitedIds.TryGetValue(project.ProjectId, out var invited) && invited.Contains(studentId)))
                .Select(project => new ProjectCandidateProjection(
                    project.ProjectId, project.Title, project.Description, project.MaxTeamSize, project.MemberIds.Count,
                    project.CreatedAt, project.CreatorName, project.UniversityName, project.FacultyCode));

            result[studentId] = RankCandidates(eligible, studentSkills, studentInterests, skillsByProject, safeMinScore, safeLimit);
        }

        return result;
    }

    #endregion

    #region Ranking & Scoring Engine

    private sealed record ProjectCandidateProjection(
        int ProjectId,
        string Title,
        string Description,
        int MaxTeamSize,
        int CurrentMemberCount,
        DateTime CreatedAt,
        string CreatorName,
        string UniversityName,
        string FacultyCode);

    private static List<ProjectMatchRecommendationDto> RankCandidates(
        IEnumerable<ProjectCandidateProjection> candidates,
        IReadOnlyDictionary<int, (string SkillName, ProficiencyLevel Level)> studentSkills,
        IReadOnlyList<string> studentInterests,
        IReadOnlyDictionary<int, IReadOnlyList<(int SkillId, string SkillName, ProficiencyLevel RequiredLevel, bool IsMandatory)>> skillsByProject,
        int minScore,
        int limit)
    {
        var ranked = new List<(ProjectMatchRecommendationDto Dto, DateTime CreatedAt)>();

        foreach (var project in candidates)
        {
            var reqSkills = skillsByProject.GetValueOrDefault(project.ProjectId) ?? [];

            var (score, matchedSkills, missingSkills, matchedInterests) = ComputeMatchScore(
                studentSkills,
                studentInterests,
                reqSkills,
                project.Title,
                project.Description);

            if (score < minScore)
                continue;

            var openSeats = Math.Max(project.MaxTeamSize - project.CurrentMemberCount, 0);
            ranked.Add((
                new ProjectMatchRecommendationDto(
                    project.ProjectId,
                    project.Title,
                    project.Description,
                    score,
                    project.CurrentMemberCount,
                    project.MaxTeamSize,
                    openSeats,
                    project.CreatorName,
                    project.UniversityName,
                    project.FacultyCode,
                    matchedSkills,
                    missingSkills,
                    matchedInterests),
                project.CreatedAt));
        }

        return ranked
            .OrderByDescending(x => x.Dto.MatchPercentage)
            .ThenByDescending(x => x.Dto.OpenSeats)
            .ThenByDescending(x => x.CreatedAt)
            .ThenBy(x => x.Dto.ProjectId)
            .Take(limit)
            .Select(x => x.Dto)
            .ToList();
    }

    public static (
        int Score,
        IReadOnlyList<string> MatchedSkills,
        IReadOnlyList<string> MissingSkills,
        IReadOnlyList<string> MatchedInterests) ComputeMatchScore(
        IReadOnlyDictionary<int, (string SkillName, ProficiencyLevel Level)> studentSkills,
        IReadOnlyList<string> studentInterests,
        IReadOnlyList<(int SkillId, string SkillName, ProficiencyLevel RequiredLevel, bool IsMandatory)> requiredSkills,
        string projectTitle,
        string projectDescription)
    {
        var mandatory = requiredSkills.Where(r => r.IsMandatory).ToList();
        var optional = requiredSkills.Where(r => !r.IsMandatory).ToList();

        List<string> matchedSkills = [];
        List<string> missingMandatory = [];
        List<string> missingOptional = [];

        var matchedMandatoryCount = 0;
        var matchedOptionalCount = 0;
        var proficiencyScoreSum = 0.0;

        foreach (var req in mandatory)
        {
            if (studentSkills.TryGetValue(req.SkillId, out var owned))
            {
                matchedMandatoryCount++;
                matchedSkills.Add(req.SkillName);
                proficiencyScoreSum += Math.Min(owned.Level.ToNumericRank() / req.RequiredLevel.ToNumericRank(), 1.0);
            }
            else
            {
                missingMandatory.Add(req.SkillName);
            }
        }

        foreach (var req in optional)
        {
            if (studentSkills.TryGetValue(req.SkillId, out var owned))
            {
                matchedOptionalCount++;
                matchedSkills.Add(req.SkillName);
                proficiencyScoreSum += Math.Min(owned.Level.ToNumericRank() / req.RequiredLevel.ToNumericRank(), 1.0);
            }
            else
            {
                missingOptional.Add(req.SkillName);
            }
        }

        double total = 0.0;

        if (mandatory.Count > 0)
        {
            // When a project specifies only mandatory skills, allocate the optional bucket into mandatory readiness cleanly.
            var mandatoryWeight = optional.Count > 0 ? 60.0 : 80.0;
            total += mandatoryWeight * ((double)matchedMandatoryCount / mandatory.Count);
        }

        if (optional.Count > 0)
        {
            // Symmetric with the mandatory-only case above: when a project lists only optional skills, the whole
            // skills bucket goes to them. Otherwise an "all nice-to-have" project capped at 40/100 and could never
            // surface as a strong match even for a perfectly matching student.
            var optionalWeight = mandatory.Count > 0 ? 20.0 : 80.0;
            total += optionalWeight * ((double)matchedOptionalCount / optional.Count);
        }

        var totalMatchedSkills = matchedMandatoryCount + matchedOptionalCount;
        if (totalMatchedSkills > 0)
        {
            total += 10.0 * (proficiencyScoreSum / totalMatchedSkills);
        }

        var distinctInterests = studentInterests
            .Where(i => !string.IsNullOrWhiteSpace(i))
            .Select(i => i.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var haystack = $"{projectTitle} {projectDescription}";
        var matchedInterests = distinctInterests
            .Where(interest => haystack.Contains(interest, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (distinctInterests.Count > 0 && matchedInterests.Count > 0)
        {
            var denominator = Math.Min(distinctInterests.Count, 3);
            total += 10.0 * Math.Min(1.0, (double)matchedInterests.Count / denominator);
        }

        var missingSkills = missingMandatory.Concat(missingOptional).ToList();
        var clamped = Math.Clamp((int)Math.Round(total, MidpointRounding.AwayFromZero), 0, 100);

        return (clamped, matchedSkills, missingSkills, matchedInterests);
    }

    #endregion

    #region Project-to-Candidate Recommendations (50/20/30 Compatibility)

    public async Task<IReadOnlyList<CandidateRecommendationDto>> GetRecommendedCandidatesForProjectAsync(
        int actorStudentId,
        int projectId,
        int maxResults = 10,
        int minMatchPercentage = 1,
        bool includeInvited = true,
        CancellationToken ct = default)
    {
        var configuredMax = _options.MaxCandidateResults is >= 1 and <= 100 ? _options.MaxCandidateResults : 20;
        var safeLimit = Math.Clamp(maxResults, 1, configuredMax);
        var safeMinScore = Math.Clamp(minMatchPercentage, 0, 100);

        var project = await db.Projects
            .AsNoTracking()
            .Where(p => p.ProjectId == projectId)
            .Select(p => new
            {
                p.ProjectId,
                p.CreatorId,
                p.Status,
                p.MaxTeamSize,
                MemberIds = p.Members.Select(m => m.StudentId).ToList()
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Project not found.");

        if (project.CreatorId != actorStudentId)
            throw new ForbiddenException("Only the project creator can view candidate recommendations for this project.");

        if (project.Status != ProjectStatus.Recruiting || project.MemberIds.Count >= project.MaxTeamSize)
            return [];

        var requiredSkills = await db.ProjectRequiredSkills
            .AsNoTracking()
            .Where(prs => prs.ProjectId == projectId)
            .Select(prs => new RequiredSkillRequirement(
                prs.SkillId,
                prs.Skill.Name,
                prs.RequiredLevel,
                prs.IsMandatory,
                prs.RequiredYearsOfExperience))
            .ToListAsync(ct);

        if (requiredSkills.Count == 0)
            return [];

        var requiredSkillIds = requiredSkills.Select(r => r.SkillId).ToHashSet();

        var existingTeamIds = project.MemberIds
            .Append(project.CreatorId)
            .Distinct()
            .ToHashSet();

        var existingTeamSkills = await db.StudentSkills
            .AsNoTracking()
            .Where(ss => existingTeamIds.Contains(ss.StudentId))
            .Select(ss => new { ss.SkillId, ss.ProficiencyLevel })
            .ToListAsync(ct);

        // Candidates are strictly disjoint from existingTeamIds, so compute the team baseline once.
        var existingTeamBestLevels = existingTeamSkills
            .GroupBy(ts => ts.SkillId)
            .ToDictionary(g => g.Key, g => g.Max(x => x.ProficiencyLevel.ToNumericRank()));

        var busyApplicantIds = await db.ProjectApplications
            .AsNoTracking()
            .Where(a => a.ProjectId == projectId
                && (a.Status == ApplicationStatus.Pending || a.Status == ApplicationStatus.Accepted))
            .Select(a => a.StudentId)
            .ToListAsync(ct);

        var now = _time.GetUtcNow().UtcDateTime;
        var pendingInvitesByStudent = (await db.ProjectInvitations
            .AsNoTracking()
            .Where(i => i.ProjectId == projectId
                && i.Status == InvitationStatus.Pending
                && (i.ExpiresAt == null || i.ExpiresAt > now))
            .Select(i => new { i.StudentId, i.InvitationId })
            .ToListAsync(ct))
            .GroupBy(x => x.StudentId)
            .ToDictionary(g => g.Key, g => g.First().InvitationId);

        var excludedIds = existingTeamIds.Concat(busyApplicantIds).ToHashSet();
        if (!includeInvited)
        {
            foreach (var invitedStudentId in pendingInvitesByStudent.Keys)
                excludedIds.Add(invitedStudentId);
        }

        // Pre-filter in SQL to students possessing at least one skill required by the project.
        var candidates = await db.Students
            .AsNoTracking()
            .Where(s => s.Role != UserRole.PlatformAdmin
                && !excludedIds.Contains(s.StudentId)
                && s.Skills.Any(ss => requiredSkillIds.Contains(ss.SkillId)))
            .Select(s => new
            {
                s.StudentId,
                s.FirstName,
                s.LastName,
                s.AcademicYear,
                s.AffiliationType,
                s.City,
                FacultyName = s.Faculty != null ? s.Faculty.Name : null,
                UniversityName = s.Faculty != null ? s.Faculty.University.Name : null,
                PhotoUrl = s.Profile != null ? s.Profile.PhotoUrl : null,
                Skills = s.Skills.Select(ss => new
                {
                    ss.SkillId,
                    SkillName = ss.Skill.Name,
                    ss.ProficiencyLevel,
                    ss.YearsOfExperience
                }).ToList()
            })
            .ToListAsync(ct);

        if (candidates.Count == 0)
            return [];

        var ranked = new List<CandidateRecommendationDto>(candidates.Count);

        foreach (var candidate in candidates)
        {
            var candidateSkills = candidate.Skills.ToDictionary(
                x => x.SkillId,
                x => new CandidateSkillInput(x.SkillName, x.ProficiencyLevel, x.YearsOfExperience));

            var compatibility = ComputeCandidateCompatibilityScore(
                candidateSkills,
                existingTeamBestLevels,
                requiredSkills,
                _options);

            if (compatibility.MatchPercentage < safeMinScore)
                continue;

            var facultyName = candidate.FacultyName ?? AffiliationFormatting.FormatAffiliationLabel(candidate.AffiliationType);
            var universityName = candidate.UniversityName
                ?? (string.IsNullOrWhiteSpace(candidate.City) ? "Egypt Open Community" : $"{candidate.City.Trim()} Community");

            var hasPendingInvite = pendingInvitesByStudent.TryGetValue(candidate.StudentId, out var pendingInviteId);
            ranked.Add(new CandidateRecommendationDto(
                candidate.StudentId,
                candidate.FirstName,
                candidate.LastName,
                candidate.AcademicYear,
                universityName,
                facultyName,
                candidate.PhotoUrl,
                compatibility.MatchPercentage,
                compatibility.SkillMatchScore,
                compatibility.ExperienceMatchScore,
                compatibility.TeamContributionScore,
                compatibility.FinalScore,
                compatibility.MatchedSkills,
                compatibility.MissingSkills,
                compatibility.AddedSkills,
                compatibility.FilledGaps,
                hasPendingInvite,
                hasPendingInvite ? pendingInviteId : null));
        }

        return ranked
            .OrderByDescending(c => c.FinalScore)
            .ThenByDescending(c => c.TeamContributionScore)
            .ThenByDescending(c => c.SkillMatchScore)
            .ThenByDescending(c => c.ExperienceMatchScore)
            .ThenBy(c => c.StudentId)
            .Take(safeLimit)
            .ToList();
    }

    public sealed record RequiredSkillRequirement(
        int SkillId,
        string SkillName,
        ProficiencyLevel RequiredLevel,
        bool IsMandatory,
        decimal? RequiredYearsOfExperience = null);

    public sealed record CandidateSkillInput(
        string SkillName,
        ProficiencyLevel Level,
        decimal YearsOfExperience);

    public sealed record CompatibilityScoreResult(
        int MatchPercentage,
        double SkillMatchScore,
        double ExperienceMatchScore,
        double TeamContributionScore,
        double FinalScore,
        IReadOnlyList<string> MatchedSkills,
        IReadOnlyList<string> MissingSkills,
        IReadOnlyList<string> AddedSkills,
        IReadOnlyList<string> FilledGaps);

    public static CompatibilityScoreResult ComputeCandidateCompatibilityScore(
        IReadOnlyDictionary<int, CandidateSkillInput> candidateSkills,
        IReadOnlyDictionary<int, double> existingTeamBestLevels,
        IReadOnlyList<RequiredSkillRequirement> requiredSkills,
        RecommendationOptions? options = null)
    {
        if (requiredSkills.Count == 0)
        {
            return new CompatibilityScoreResult(0, 0, 0, 0, 0, [], [], [], []);
        }

        var cfg = options ?? new RecommendationOptions();
        var mandatoryWeight = cfg.MandatorySkillWeight > 0 ? cfg.MandatorySkillWeight : 2.0;
        var optionalWeight = cfg.OptionalSkillWeight > 0 ? cfg.OptionalSkillWeight : 1.0;
        var skillWeight = cfg.SkillMatchWeight >= 0 ? cfg.SkillMatchWeight : 0.50;
        var expWeight = cfg.ExperienceMatchWeight >= 0 ? cfg.ExperienceMatchWeight : 0.20;
        var contribWeight = cfg.TeamContributionWeight >= 0 ? cfg.TeamContributionWeight : 0.30;

        double totalWeight = 0.0;
        double weightedSkillSum = 0.0;
        double weightedContributionSum = 0.0;

        double expTotalWeight = 0.0;
        double weightedExpSum = 0.0;

        List<string> matchedSkills = [];
        List<string> missingSkills = [];
        List<string> filledGaps = [];

        foreach (var req in requiredSkills)
        {
            var weight = req.IsMandatory ? mandatoryWeight : optionalWeight;
            var requiredLevel = req.RequiredLevel.ToNumericRank();
            var bestTeamLevel = existingTeamBestLevels.GetValueOrDefault(req.SkillId, 0.0);

            var hasSkill = candidateSkills.TryGetValue(req.SkillId, out var owned);
            var candidateLevel = hasSkill ? owned!.Level.ToNumericRank() : 0.0;

            if (hasSkill)
                matchedSkills.Add(req.SkillName);
            else
                missingSkills.Add(req.SkillName);

            // Skill Match: min(CandidateLevel / RequiredLevel, 1) * 100
            var skillScore = Math.Min(candidateLevel / requiredLevel, 1.0) * 100.0;
            weightedSkillSum += weight * skillScore;

            // Experience Match: only include skills with RequiredYearsOfExperience > 0
            if (req.RequiredYearsOfExperience is > 0m)
            {
                var expScore = hasSkill && owned!.YearsOfExperience > 0m
                    ? Math.Min((double)owned.YearsOfExperience / (double)req.RequiredYearsOfExperience.Value, 1.0) * 100.0
                    : 0.0;
                weightedExpSum += weight * expScore;
                expTotalWeight += weight;
            }

            // Team Contribution: Improvement = NewCoverage - OldCoverage
            var oldCoverage = Math.Min(bestTeamLevel / requiredLevel, 1.0);
            var newCoverage = Math.Min(Math.Max(bestTeamLevel, candidateLevel) / requiredLevel, 1.0);
            var improvement = newCoverage - oldCoverage;
            weightedContributionSum += weight * improvement;

            if (improvement > 0.0)
                filledGaps.Add(req.SkillName);

            totalWeight += weight;
        }

        var addedSkills = candidateSkills
            .Where(kv => !existingTeamBestLevels.TryGetValue(kv.Key, out var teamLvl) || teamLvl <= 0.0)
            .Select(kv => kv.Value.SkillName)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Candidates sharing zero required skills with the project must never receive a ghost experience score.
        if (matchedSkills.Count == 0)
        {
            return new CompatibilityScoreResult(
                0, 0, 0, 0, 0,
                matchedSkills,
                missingSkills,
                addedSkills,
                filledGaps);
        }

        var skillMatch = Math.Clamp(weightedSkillSum / totalWeight, 0.0, 100.0);
        var teamContribution = Math.Clamp((weightedContributionSum / totalWeight) * 100.0, 0.0, 100.0);

        double experienceMatch;
        double finalScore;

        if (expTotalWeight > 0.0)
        {
            experienceMatch = Math.Clamp(weightedExpSum / expTotalWeight, 0.0, 100.0);
            var weightSum = skillWeight + expWeight + contribWeight;
            var normSkill = weightSum > 0.0 ? skillWeight / weightSum : 0.50;
            var normExp = weightSum > 0.0 ? expWeight / weightSum : 0.20;
            var normContrib = weightSum > 0.0 ? contribWeight / weightSum : 0.30;
            finalScore = Math.Clamp((skillMatch * normSkill) + (experienceMatch * normExp) + (teamContribution * normContrib), 0.0, 100.0);
        }
        else
        {
            // When no required skill specifies RequiredYearsOfExperience, dynamically redistribute the experience bucket
            // across Skill Match and Team Contribution (62.5% / 37.5% at default 50/20/30 weights).
            experienceMatch = 0.0;
            var nonExpSum = skillWeight + contribWeight;
            var normSkill = nonExpSum > 0.0 ? skillWeight / nonExpSum : 0.625;
            var normContrib = nonExpSum > 0.0 ? contribWeight / nonExpSum : 0.375;
            finalScore = Math.Clamp((skillMatch * normSkill) + (teamContribution * normContrib), 0.0, 100.0);
        }

        var roundedSkill = Math.Round(skillMatch, 2, MidpointRounding.AwayFromZero);
        var roundedExp = Math.Round(experienceMatch, 2, MidpointRounding.AwayFromZero);
        var roundedContrib = Math.Round(teamContribution, 2, MidpointRounding.AwayFromZero);
        var roundedFinal = Math.Round(finalScore, 2, MidpointRounding.AwayFromZero);
        var matchPct = Math.Clamp((int)Math.Round(finalScore, MidpointRounding.AwayFromZero), 0, 100);

        return new CompatibilityScoreResult(
            matchPct,
            roundedSkill,
            roundedExp,
            roundedContrib,
            roundedFinal,
            matchedSkills,
            missingSkills,
            addedSkills,
            filledGaps);
    }

    #endregion
}
