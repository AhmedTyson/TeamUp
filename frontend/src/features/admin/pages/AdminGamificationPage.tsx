/**
 * @date 2026-12-06
 * @purpose Dedicated PlatformAdmin route page (/admin/gamification) housing Badge Catalog CRUD, Manual Badge Awarding, and Audited Manual XP Adjustments.
 */
import { AdminGamificationGovernance } from "@/features/gamification/AdminGamificationGovernance";
import { AdminConsoleLayout } from "../components/AdminConsoleLayout";

export function AdminGamificationPage() {
  return (
    <AdminConsoleLayout
      title="Badges & XP Governance"
      description="Manage unlockable campus achievement badges, issue manual awards, and record audited manual score adjustments."
    >
      <AdminGamificationGovernance />
    </AdminConsoleLayout>
  );
}
