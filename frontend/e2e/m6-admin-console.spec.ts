/**
 * @date 2026-12-06
 * @purpose Playwright E2E suite verifying upgraded PlatformAdmin Console across Overview, Invitations Moderation, Roles, Audit Logs, Catalog, Restore, Gamification, and Communications.
 */
import path from "node:path";
import { expect, test, type Page } from "@playwright/test";

const SCREENSHOT_DIR = process.env.TEAMUP_E2E_SCREENSHOT_DIR;

async function capture(page: Page, filename: string) {
  if (!SCREENSHOT_DIR) return;
  await page.screenshot({
    path: path.join(SCREENSHOT_DIR, filename),
    fullPage: true,
  });
}

test.describe("M6 PlatformAdmin Upgraded Console E2E", () => {
  test("verifies all upgraded admin console screens, server-side role filter, audit facets/CSV button, invitations moderation, and mobile responsiveness", async ({
    page,
  }) => {
    const pageErrors: string[] = [];
    page.on("pageerror", (err) => pageErrors.push(err.message));

    await page.goto("/auth/login");
    await page.getByRole("button", { name: /PlatformAdmin/i }).click();
    await page.getByRole("button", { name: /^Sign In$/i }).click();
    await page.waitForURL((url) => !url.pathname.startsWith("/auth/login"), { timeout: 15_000 });

    // 1. Upgraded Overview Dashboard (/admin)
    await page.goto("/admin");
    await expect(page.getByRole("heading", { name: /Platform Overview/i })).toBeVisible();
    await expect(page.getByText(/Health & Invitations Funnel/i)).toBeVisible();
    await expect(page.getByText(/Recent Governance Activity/i)).toBeVisible();
    await expect(page.getByText(/across all 8 entity types/i)).toBeVisible();
    await capture(page, "11-admin-overview-dashboard.png");

    // 2. Project Invitations Moderation (/admin/invitations)
    await page.goto("/admin/invitations");
    await expect(
      page.getByRole("heading", { name: /Project Invitations Moderation/i }),
    ).toBeVisible();
    await expect(page.locator("tbody tr td a").first()).toBeVisible();
    await capture(page, "12-admin-invitations-moderation.png");

    // 3. Role Governance with server-side role filter & self-row badge (/admin/roles)
    await page.goto("/admin/roles");
    await expect(page.getByRole("heading", { name: /Student Role Governance/i })).toBeVisible();
    await page.getByRole("button", { name: /^Platform Admins$/i }).click();
    await expect(page).toHaveURL(/role=PlatformAdmin/);
    await expect(page.getByText("You").first()).toBeVisible();
    await capture(page, "13-admin-roles-governance.png");

    // 4. Activity Log with date/entity/search filters & CSV/JSON export (/admin/audit-logs)
    await page.goto("/admin/audit-logs");
    await expect(page.getByRole("heading", { name: /Activity Log/i })).toBeVisible();
    await expect(page.getByRole("button", { name: /Export CSV/i })).toBeVisible();
    await expect(page.getByLabel(/From date/i)).toBeVisible();
    await expect(page.getByRole("button", { name: /Inspect Diff/i }).first()).toBeVisible();
    await capture(page, "14-admin-audit-logs.png");

    // 5. Badges & XP Governance dedicated route (/admin/gamification)
    await page.goto("/admin/gamification");
    await expect(page.getByRole("heading", { name: /Badges & XP Governance/i })).toBeVisible();

    // 6. Reports & Comms with strict sandbox="" & Dry-Run Preview (/admin/communications)
    await page.goto("/admin/communications");
    await expect(page.getByRole("heading", { name: /Reports & Comms/i })).toBeVisible();
    await expect(page.getByRole("button", { name: /Dry-Run Preview/i })).toBeVisible();
    await expect(
      page.getByText(/Spring Inter-University Hackathon Registration Open/i),
    ).toHaveCount(0);
    await capture(page, "15-admin-communications.png");

    // 7. Archive / Restore with search & entity pills (/admin/restore)
    await page.goto("/admin/restore");
    await expect(
      page.getByRole("heading", { name: /^Archived Records$/i, level: 1 }),
    ).toBeVisible();

    // 8. Mobile Admin Overview check (390x844) — no horizontal overflow
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto("/admin");
    await expect(page.getByRole("heading", { name: /Platform Overview/i })).toBeVisible();
    await page.waitForTimeout(200);
    const hasOverflow = await page.evaluate(
      () => document.documentElement.scrollWidth > document.documentElement.clientWidth + 2,
    );
    expect(hasOverflow).toBe(false);
    await capture(page, "16-admin-overview-mobile.png");

    expect(pageErrors).toEqual([]);
  });
});
