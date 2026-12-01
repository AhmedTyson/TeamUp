/**
 * @date 2026-12-01
 * @purpose Ordered 6-level ProficiencyLevel metadata and numeric rank comparison helpers aligned with TeamUp.Domain.Enums.ProficiencyLevelExtensions.
 */
import { PROFICIENCY_LEVELS, type ProficiencyLevel } from "@/api/enums";

export const PROFICIENCY_LEVEL_LIST: readonly ProficiencyLevel[] = [
  PROFICIENCY_LEVELS.Beginner,
  PROFICIENCY_LEVELS.Elementary,
  PROFICIENCY_LEVELS.Intermediate,
  PROFICIENCY_LEVELS.Proficient,
  PROFICIENCY_LEVELS.Advanced,
  PROFICIENCY_LEVELS.Expert,
] as const;

const PROFICIENCY_RANK_MAP: Record<ProficiencyLevel, number> = {
  Beginner: 1,
  Elementary: 2,
  Intermediate: 3,
  Proficient: 4,
  Advanced: 5,
  Expert: 6,
};

export function getProficiencyRank(level: ProficiencyLevel): number {
  return PROFICIENCY_RANK_MAP[level] ?? 1;
}

export function meetsRequiredProficiency(
  ownedLevel: ProficiencyLevel,
  requiredLevel: ProficiencyLevel,
): boolean {
  return getProficiencyRank(ownedLevel) >= getProficiencyRank(requiredLevel);
}
