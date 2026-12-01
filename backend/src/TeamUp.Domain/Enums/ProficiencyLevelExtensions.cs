// Date: 2026-12-01
// Purpose: Centralized 1-based numeric ranking helper for ProficiencyLevel so matching and compatibility engines stay synchronized with the 6-level proficiency scale.

namespace TeamUp.Domain.Enums;

public static class ProficiencyLevelExtensions
{
    public static double ToNumericRank(this ProficiencyLevel level) => level switch
    {
        ProficiencyLevel.Beginner => 1.0,
        ProficiencyLevel.Elementary => 2.0,
        ProficiencyLevel.Intermediate => 3.0,
        ProficiencyLevel.Proficient => 4.0,
        ProficiencyLevel.Advanced => 5.0,
        ProficiencyLevel.Expert => 6.0,
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, "Unsupported proficiency level.")
    };
}
