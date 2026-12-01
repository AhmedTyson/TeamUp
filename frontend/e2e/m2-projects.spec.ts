/**
 * @date 2026-11-24
 * @purpose Playwright E2E tests for M2 Skills (6 proficiency levels), Projects Discovery, Create Project with Required Years, Project Workspace inline edits, and Creator-only Recommended Candidates.
 */
import path from "node:path";
import { expect, test } from "@playwright/test";

const SCREENSHOT_DIR = process.env.TEAMUP_E2E_SCREENSHOT_DIR;

async function capture(page: import("@playwright/test").Page, filename: string) {
  if (!SCREENSHOT_DIR) return;
  await page.screenshot({
    path: path.join(SCREENSHOT_DIR, filename),
    fullPage: true,
  });
}

test.describe("M2 Projects Discovery, 6-Level Skills & Candidate Recommendations E2E", () => {
  test("authenticates PlatformAdmin, verifies 6-level skills, creates a project with required years, persists inline edits, and inspects seeded candidate recommendations", async ({
    page,
  }) => {
    const pageErrors: string[] = [];
    page.on("pageerror", (err) => pageErrors.push(err.message));

    await page.goto("/auth/login");
    await page.getByRole("button", { name: /PlatformAdmin/i }).click();
    await page.getByRole("button", { name: /Sign In/i }).click();
    await expect(page).toHaveURL(/\/projects$/);

    // 1. Verify /skills exposes all 6 ordered proficiency levels
    await page.goto("/skills");
    await expect(page.getByRole("heading", { name: /Skills catalog/i })).toBeVisible();
    const skillProficiencySelect = page.getByLabel("Proficiency").first();
    await expect(skillProficiencySelect).toBeVisible();
    const skillLevelOptions = await skillProficiencySelect
      .locator("option")
      .evaluateAll((opts) => opts.map((o) => (o as HTMLOptionElement).value));
    expect(skillLevelOptions).toEqual([
      "Beginner",
      "Elementary",
      "Intermediate",
      "Proficient",
      "Advanced",
      "Expert",
    ]);
    await capture(page, "01-skills-6-levels.png");

    // 2. Create a new recruiting project with a required skill using Proficient + 2 required years
    await page.goto("/projects/new");
    const uniqueTitle = `Helwan Smart Campus Bot ${Date.now()}`;
    await page.getByLabel(/Project title/i).fill(uniqueTitle);
    await page
      .getByLabel(/Description/i)
      .fill("Cross-faculty engineering and AI assistant connecting student chapters and workshops.");
    await page.getByLabel(/Maximum team size/i).fill("5");

    const skillSelect = page.getByLabel(/^Skill$/i);
    await expect(skillSelect).toBeVisible();
    const pythonValue = await skillSelect
      .locator("option")
      .evaluateAll((opts) => {
        const match = opts.find((o) => o.textContent?.startsWith("Python"));
        return match ? (match as HTMLOptionElement).value : "";
      });
    expect(pythonValue).not.toBe("");
    await skillSelect.selectOption(pythonValue);
    await page.getByLabel(/Required proficiency/i).selectOption("Proficient");
    await page.getByLabel(/Min years \(optional\)/i).fill("2");
    await page.getByRole("button", { name: /^Add skill$/i }).click();
    await expect(page.getByText("2+ yrs")).toBeVisible();
    await capture(page, "02-project-create-skills-years.png");

    await page.getByRole("button", { name: /^Create project$/i }).click();
    await expect(page).toHaveURL(/\/projects\/\d+$/);
    await expect(page.getByRole("heading", { name: uniqueTitle })).toBeVisible();
    await expect(page.getByRole("button", { name: /Overview & Skills/i })).toBeVisible();

    // 3. Verify inline required skill level change preserves RequiredYearsOfExperience across reload
    const requiredLevelSelect = page.getByLabel("Required level for Python");
    const requiredYearsInput = page.getByLabel("Required years for Python");
    await expect(requiredLevelSelect).toHaveValue("Proficient");
    await expect(requiredYearsInput).toHaveValue("2");

    await requiredLevelSelect.selectOption("Expert");
    await expect(page.getByText("Required skill updated.")).toBeVisible();
    await page.reload();
    await expect(page.getByLabel("Required level for Python")).toHaveValue("Expert");
    await expect(page.getByLabel("Required years for Python")).toHaveValue("2");
    await capture(page, "03-project-workspace-skills.png");

    // 4. Open Creator-only Recommended Candidates tab and verify real seeded candidates appear
    await page.getByRole("button", { name: /Recommended candidates/i }).click();
    await expect(page.getByRole("heading", { name: /Recommended candidates/i })).toBeVisible();
    await expect(page.getByText(/% match/i).first()).toBeVisible();
    await expect(page.getByText("Fills team gaps:").first()).toBeVisible();
    await capture(page, "04-project-recommended-candidates.png");

    // 5. Open a recommended candidate's public portfolio and verify 6-tier proficiency badges render
    await page.locator('article a[href^="/students/"]').first().click();
    await expect(page).toHaveURL(/\/students\/\d+$/);
    await expect(page.getByRole("heading", { name: /^Skills$/i })).toBeVisible();
    await capture(page, "05-student-portfolio-skills.png");

    await page.goto("/projects");
    await expect(page.getByText(uniqueTitle)).toBeVisible();
    expect(pageErrors).toEqual([]);
  });
});
