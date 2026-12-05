// Date: 2026-11-24
// Purpose: Freelancer-style portfolio-to-project recommendation contract scoring recruiting squads against a student's skills and interests.

namespace TeamUp.Application.Projects;

public sealed record ProjectMatchRecommendationDto(
    int ProjectId,
    string Title,
    string Description,
    int MatchPercentage,
    int CurrentMemberCount,
    int MaxTeamSize,
    int OpenSeats,
    string CreatorName,
    string UniversityName,
    string FacultyCode,
    IReadOnlyList<string> MatchedSkills,
    IReadOnlyList<string> MissingSkills,
    IReadOnlyList<string> MatchedInterests);

public sealed record CandidateRecommendationDto(
    int StudentId,
    string FirstName,
    string LastName,
    int AcademicYear,
    string UniversityName,
    string FacultyName,
    string? PhotoUrl,
    int MatchPercentage,
    double SkillMatchScore,
    double ExperienceMatchScore,
    double TeamContributionScore,
    double FinalScore,
    IReadOnlyList<string> MatchedSkills,
    IReadOnlyList<string> MissingSkills,
    IReadOnlyList<string> AddedSkills,
    IReadOnlyList<string> FilledGaps,
    bool HasPendingInvitation = false,
    int? PendingInvitationId = null);

public interface IProjectRecommendationService
{
    Task<IReadOnlyList<ProjectMatchRecommendationDto>> GetRecommendedProjectsForStudentAsync(
        int studentId,
        int maxResults = 5,
        int minMatchPercentage = 1,
        CancellationToken ct = default);

    /// <summary>
    /// Batch variant for fan-out scenarios (email digests): loads the recruiting-project pool and all recipients'
    /// skills/interests once instead of re-querying per student. Semantics are identical to the single-student method.
    /// </summary>
    Task<IReadOnlyDictionary<int, IReadOnlyList<ProjectMatchRecommendationDto>>> GetRecommendedProjectsForStudentsAsync(
        IReadOnlyCollection<int> studentIds,
        int maxResults = 5,
        int minMatchPercentage = 1,
        CancellationToken ct = default);

    /// <summary>
    /// Recommends eligible candidate students for a recruiting project using the 50/20/30 team compatibility model.
    /// </summary>
    Task<IReadOnlyList<CandidateRecommendationDto>> GetRecommendedCandidatesForProjectAsync(
        int actorStudentId,
        int projectId,
        int maxResults = 10,
        int minMatchPercentage = 1,
        bool includeInvited = true,
        CancellationToken ct = default);
}
