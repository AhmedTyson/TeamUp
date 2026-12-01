// Date: 2026-12-01
// Purpose: Configurable weights and limits for the candidate compatibility recommendation engine so scoring can be tuned without code changes.

using System.ComponentModel.DataAnnotations;

namespace TeamUp.Application.Common.Security;

public sealed class RecommendationOptions
{
    public const string SectionName = "Recommendations";

    /// <summary>Weight assigned to required skill proficiency match (default 50%).</summary>
    [Range(0.0, 1.0)]
    public double SkillMatchWeight { get; set; } = 0.50;

    /// <summary>Weight assigned to required years of experience match when configured on project skills (default 20%).</summary>
    [Range(0.0, 1.0)]
    public double ExperienceMatchWeight { get; set; } = 0.20;

    /// <summary>Weight assigned to team skill-gap improvement (default 30%).</summary>
    [Range(0.0, 1.0)]
    public double TeamContributionWeight { get; set; } = 0.30;

    /// <summary>Relative multiplier for mandatory required skills compared to optional skills (default 2.0).</summary>
    [Range(0.1, 10.0)]
    public double MandatorySkillWeight { get; set; } = 2.0;

    /// <summary>Relative multiplier for optional/preferred project skills (default 1.0).</summary>
    [Range(0.1, 10.0)]
    public double OptionalSkillWeight { get; set; } = 1.0;

    /// <summary>Upper bound on candidate recommendations returned by a single request.</summary>
    [Range(1, 100)]
    public int MaxCandidateResults { get; set; } = 20;
}
