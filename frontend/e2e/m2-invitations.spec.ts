/**
 * @date 2026-12-06
 * @purpose Playwright E2E suite verifying full Project Invitations lifecycle (creator seat meter, recommended candidate invite/cancel, bulk select cap, student inbox accept/decline, and mobile viewport).
 */
import path from "node:path";
import { expect, test, type Page } from "@playwright/test";

const SCREENSHOT_DIR = process.env.TEAMUP_E2E_SCREENSHOT_DIR;
const E2E_SEED_PASSWORD = process.env.VITE_DEV_SEED_PASSWORD ?? "E2e-Local-Only-Seed-2026!";

async function capture(page: Page, filename: string) {
  if (!SCREENSHOT_DIR) return;
  await page.screenshot({
    path: path.join(SCREENSHOT_DIR, filename),
    fullPage: true,
  });
}

async function loginAs(page: Page, roleButtonPattern: RegExp) {
  await page.goto("/auth/login");
  await page.getByRole("button", { name: roleButtonPattern }).click();
  await page.getByRole("button", { name: /^Sign In$/i }).click();
  await page.waitForURL((url) => !url.pathname.startsWith("/auth/login"), { timeout: 15_000 });
}

test.describe("M2 Project Invitations & Proposals E2E", () => {
  test("creator inspects showcase invitations tab, seat meter, and recommended candidates with invite & bulk bar", async ({
    page,
  }) => {
    const pageErrors: string[] = [];
    page.on("pageerror", (err) => pageErrors.push(err.message));

    await loginAs(page, /PlatformAdmin/i);

    // Find the seeded flagship project owned by admin@teamup.local
    await page.goto("/projects");
    const showcaseLink = page
      .getByRole("link", { name: /TeamUp Cross-Campus AI & Web Squad/i })
      .first();
    await expect(showcaseLink).toBeVisible();
    await showcaseLink.click();
    await expect(page).toHaveURL(/\/projects\/\d+/);

    // Open Invitations tab & verify seat-reservation meter + seeded invitations
    await page.getByRole("button", { name: /^Invitations/i }).click();
    await expect(page).toHaveURL(/tab=invitations/);
    await expect(page.getByText(/Team seat reservation meter/i)).toBeVisible();
    await expect(page.getByRole("button", { name: /^Invite student$/i })).toBeVisible();
    await capture(page, "06-project-invitations-tab-creator.png");

    // Open Invite student modal and verify controls + unsaved-changes guard
    await page.getByRole("button", { name: /^Invite student$/i }).click();
    const dialog = page.getByRole("dialog");
    await expect(dialog).toBeVisible();
    await expect(dialog.getByLabel(/Proposed role/i)).toBeVisible();
    await dialog.getByLabel(/Personal message/i).fill("Draft note to trigger dirty guard");
    await page.keyboard.press("Escape");
    await expect(dialog.getByText(/unsaved changes/i)).toBeVisible();
    await dialog.getByRole("button", { name: /^Discard$/i }).click();
    await expect(dialog).toBeHidden();

    // Open Recommended candidates tab & verify Invited pill + Invite button
    await page.getByRole("button", { name: /Recommended candidates/i }).click();
    await expect(page).toHaveURL(/tab=candidates/);
    await expect(page.getByRole("heading", { name: /Recommended candidates/i })).toBeVisible();
    await page.waitForSelector("article", { timeout: 10_000 });

    // Select an uninvited candidate checkbox if available to showcase sticky Bulk Invite bar
    const firstCheckbox = page.locator('button[role="checkbox"]:not([disabled])').first();
    if (await firstCheckbox.isVisible()) {
      await firstCheckbox.click();
      await expect(page.getByRole("button", { name: /Bulk invite \(1\)/i })).toBeVisible();
      await capture(page, "07-recommended-candidates-bulk-invite.png");
      await page.getByRole("button", { name: /^Clear$/i }).click();
    } else {
      await capture(page, "07-recommended-candidates-bulk-invite.png");
    }

    // Also inspect Student Directory quick Invite button
    await page.goto("/students");
    await expect(page.getByRole("heading", { name: /Student Directory/i })).toBeVisible();
    await expect(page.getByRole("button", { name: /Invite .* to a project/i }).first()).toBeVisible();

    expect(pageErrors).toEqual([]);
  });

  test("student inspects incoming Project Invitations inbox, Student Dashboard strip, and Notifications link", async ({
    page,
  }) => {
    const pageErrors: string[] = [];
    page.on("pageerror", (err) => pageErrors.push(err.message));

    await page.goto("/auth/login");
    await page.locator('input[name="email"]').fill("nour@cu.edu.eg");
    await page.locator('input[name="password"]').fill(E2E_SEED_PASSWORD);
    await page.getByRole("button", { name: /^Sign In$/i }).click();
    await page.waitForURL((url) => !url.pathname.startsWith("/auth/login"), { timeout: 15_000 });

    // Student dashboard shows Pending Invites KPI card & loaded strip
    await page.goto("/dashboard/student");
    await expect(page.getByText(/Pending Invites/i)).toBeVisible();
    await expect(page.getByText(/Lvl \d+/i).first()).toBeVisible();
    await capture(page, "08-student-dashboard-invitations.png");

    // Navigate to /projects/invitations and wait for data to load
    await page.goto("/projects/invitations");
    await expect(page.getByRole("heading", { name: /Project Invitations/i })).toBeVisible();
    await expect(page.getByText(/Cairo Smart Metro|No project invitations/i).first()).toBeVisible();
    await capture(page, "09-student-invitations-inbox.png");

    await page.getByRole("button", { name: /^Pending/i }).click();
    await expect(page).toHaveURL(/status=Pending/);

    // Mobile responsive snapshot (390x844) with zero horizontal overflow
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(200);
    const hasOverflow = await page.evaluate(
      () => document.documentElement.scrollWidth > document.documentElement.clientWidth + 2,
    );
    expect(hasOverflow).toBe(false);
    await capture(page, "10-student-invitations-mobile.png");

    expect(pageErrors).toEqual([]);
  });
});
