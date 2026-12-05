/**
 * @date 2026-12-06
 * @purpose Vitest coverage for Project Invitations pages, tabs, modals, bulk invite capacity capping, and Modal/ConfirmDialog/Tabs accessibility hardening.
 */
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  INVITATION_STATUSES,
  PROJECT_STATUSES,
  invitationsApi,
  projectsApi,
  type CandidateRecommendationDto,
  type ProjectInvitationDto,
} from "@/api";
import { AppCoreProviders } from "@/app/providers";
import { ConfirmDialog, Modal, Tabs } from "@/components/ui";
import { ProjectInvitationsPage } from "@/features/projects/ProjectInvitationsPage";
import { ProjectInvitationsTab } from "@/features/projects/components/ProjectInvitationsTab";
import { ProjectRecommendedCandidatesTab } from "@/features/projects/components/ProjectRecommendedCandidatesTab";

const FUTURE_ISO = new Date(Date.now() + 5 * 24 * 60 * 60 * 1000).toISOString();

const SAMPLE_INVITATIONS: ProjectInvitationDto[] = [
  {
    invitationId: 101,
    projectId: 12,
    projectTitle: "Cairo Smart Metro Predictor",
    projectDescription: "Live transit crowding ML model for Cairo Metro Line 1-3.",
    projectStatus: PROJECT_STATUSES.Recruiting,
    currentMemberCount: 2,
    maxTeamSize: 5,
    studentId: 9,
    studentName: "Nour El-Din",
    senderId: 1,
    senderName: "Omar Mostafa",
    message: "Your PyTorch experience would be a huge boost for our team.",
    status: INVITATION_STATUSES.Pending,
    createdAt: "2026-12-05T10:00:00Z",
    respondedAt: null,
    proposedRole: "AI / ML Engineer",
    expiresAt: FUTURE_ISO,
    studentPhotoUrl: null,
    senderPhotoUrl: null,
    projectCoverImageUrl: null,
    studentFacultyName: "Computer Science",
    studentUniversityName: "Cairo University",
    isExpired: false,
  },
  {
    invitationId: 102,
    projectId: 15,
    projectTitle: "Delta AgriTech IoT",
    projectDescription: "Smart irrigation sensors.",
    projectStatus: PROJECT_STATUSES.Recruiting,
    currentMemberCount: 3,
    maxTeamSize: 4,
    studentId: 9,
    studentName: "Nour El-Din",
    senderId: 2,
    senderName: "Salma Tarek",
    message: null,
    status: INVITATION_STATUSES.Rejected,
    createdAt: "2026-12-01T10:00:00Z",
    respondedAt: "2026-12-02T12:00:00Z",
    proposedRole: "Embedded Lead",
    expiresAt: FUTURE_ISO,
    studentPhotoUrl: null,
    senderPhotoUrl: null,
    projectCoverImageUrl: null,
    studentFacultyName: "Engineering",
    studentUniversityName: "Ain Shams University",
    isExpired: false,
  },
];

const SAMPLE_CANDIDATES: CandidateRecommendationDto[] = [
  {
    studentId: 21,
    firstName: "Seif",
    lastName: "Wael",
    academicYear: 3,
    universityName: "Helwan University",
    facultyName: "BIS",
    photoUrl: null,
    matchPercentage: 88,
    skillMatchScore: 90,
    experienceMatchScore: 80,
    teamContributionScore: 85,
    finalScore: 88,
    matchedSkills: ["React", "TypeScript"],
    missingSkills: [],
    addedSkills: ["Docker"],
    filledGaps: ["React"],
    hasPendingInvitation: true,
    pendingInvitationId: 501,
  },
  {
    studentId: 22,
    firstName: "Hana",
    lastName: "Karim",
    academicYear: 4,
    universityName: "Cairo University",
    facultyName: "FCAI",
    photoUrl: null,
    matchPercentage: 82,
    skillMatchScore: 85,
    experienceMatchScore: 75,
    teamContributionScore: 80,
    finalScore: 82,
    matchedSkills: ["Python"],
    missingSkills: [],
    addedSkills: [],
    filledGaps: ["Python"],
    hasPendingInvitation: false,
    pendingInvitationId: null,
  },
  {
    studentId: 23,
    firstName: "Youssef",
    lastName: "Adel",
    academicYear: 2,
    universityName: "Ain Shams University",
    facultyName: "Engineering",
    photoUrl: null,
    matchPercentage: 74,
    skillMatchScore: 70,
    experienceMatchScore: 0,
    teamContributionScore: 82,
    finalScore: 74,
    matchedSkills: ["SQL"],
    missingSkills: ["Python"],
    addedSkills: [],
    filledGaps: ["SQL"],
    hasPendingInvitation: false,
    pendingInvitationId: null,
  },
];

function wrap(ui: React.ReactElement, initialEntries = ["/projects/invitations"]) {
  return render(
    <MemoryRouter initialEntries={initialEntries}>
      <AppCoreProviders>{ui}</AppCoreProviders>
    </MemoryRouter>,
  );
}

describe("Project Invitations UI & UIKit accessibility", () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("renders student invitations inbox, filters by status, and confirms accept/decline", async () => {
    vi.spyOn(invitationsApi, "getMyInvitations").mockResolvedValue(SAMPLE_INVITATIONS);
    const acceptSpy = vi
      .spyOn(invitationsApi, "acceptInvitation")
      .mockResolvedValue({ ...SAMPLE_INVITATIONS[0]!, status: INVITATION_STATUSES.Accepted });
    const rejectSpy = vi
      .spyOn(invitationsApi, "rejectInvitation")
      .mockResolvedValue({ ...SAMPLE_INVITATIONS[0]!, status: INVITATION_STATUSES.Rejected });

    wrap(<ProjectInvitationsPage />);

    expect(await screen.findByText("Cairo Smart Metro Predictor")).toBeInTheDocument();
    expect(screen.getByText("Delta AgriTech IoT")).toBeInTheDocument();
    expect(screen.getByText("AI / ML Engineer")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: /Pending/i }));
    expect(screen.getByText("Cairo Smart Metro Predictor")).toBeInTheDocument();
    expect(screen.queryByText("Delta AgriTech IoT")).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: /Accept & join/i }));
    await waitFor(() => expect(acceptSpy).toHaveBeenCalledWith(101));

    fireEvent.click(screen.getByRole("button", { name: /^Decline$/i }));
    expect(await screen.findByText("Decline project invitation?")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /Decline invitation/i }));
    await waitFor(() => expect(rejectSpy).toHaveBeenCalledWith(101));
  });

  it("renders creator invitations tab with seat meter, cancel dialog, and re-invite button", async () => {
    vi.spyOn(invitationsApi, "getProjectInvitations").mockResolvedValue(SAMPLE_INVITATIONS);
    const cancelSpy = vi
      .spyOn(invitationsApi, "cancelInvitation")
      .mockResolvedValue({ ...SAMPLE_INVITATIONS[0]!, status: INVITATION_STATUSES.Cancelled });

    wrap(
      <ProjectInvitationsTab
        projectId={12}
        projectTitle="Cairo Smart Metro Predictor"
        projectStatus={PROJECT_STATUSES.Recruiting}
        teamSize={2}
        maxTeamSize={5}
      />,
    );

    expect(screen.getByText(/Team seat reservation meter/i)).toBeInTheDocument();
    expect(await screen.findByRole("button", { name: /Re-invite/i })).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: /Cancel invite/i }));
    expect(await screen.findByText("Cancel pending invitation?")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /Cancel invitation/i }));
    await waitFor(() => expect(cancelSpy).toHaveBeenCalledWith(12, 101));
  });

  it("caps bulk-invite selection at unreserved open seats and shows Invited badge", async () => {
    vi.spyOn(projectsApi, "getRecommendations").mockResolvedValue(SAMPLE_CANDIDATES);

    wrap(
      <ProjectRecommendedCandidatesTab
        projectId={12}
        projectTitle="Cairo Smart Metro Predictor"
        projectStatus={PROJECT_STATUSES.Recruiting}
        teamSize={2}
        maxTeamSize={4}
        pendingInvitationCount={1}
        hasRequiredSkills
      />,
    );

    expect(await screen.findByText("Seif Wael")).toBeInTheDocument();
    expect(screen.getByText("Invited")).toBeInTheDocument();

    const hanaCheckbox = screen.getByRole("checkbox", {
      name: /Select Hana Karim for bulk invite/i,
    });
    const youssefCheckbox = screen.getByRole("checkbox", {
      name: /Select Youssef Adel for bulk invite/i,
    });

    fireEvent.click(hanaCheckbox);
    expect(screen.getByRole("button", { name: /Bulk invite \(1\)/i })).toBeInTheDocument();
    // Only 1 unreserved seat (4 - 2 - 1 = 1), so second uninvited checkbox is disabled.
    expect(youssefCheckbox).toBeDisabled();
  });

  it("Modal shows inline discard confirmation when isDirty=true and ConfirmDialog blocks close while isLoading", () => {
    const onClose = vi.fn();
    const { rerender } = render(
      <Modal open onClose={onClose} title="Edit draft" isDirty>
        <input aria-label="Draft input" defaultValue="hello" />
      </Modal>,
    );

    fireEvent.keyDown(window, { key: "Escape" });
    expect(onClose).not.toHaveBeenCalled();
    expect(screen.getByText(/unsaved changes/i)).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: /Discard/i }));
    expect(onClose).toHaveBeenCalledTimes(1);

    const onConfirmClose = vi.fn();
    rerender(
      <ConfirmDialog
        open
        onClose={onConfirmClose}
        onConfirm={vi.fn()}
        title="Working"
        description="Please wait"
        isLoading
      />,
    );
    fireEvent.keyDown(window, { key: "Escape" });
    expect(onConfirmClose).not.toHaveBeenCalled();
  });

  it("Tabs omits aria-controls on inactive tabs whose panels are not mounted", () => {
    render(
      <Tabs
        items={[
          { id: "one", label: "Tab One", content: <div>Panel 1</div> },
          { id: "two", label: "Tab Two", content: <div>Panel 2</div> },
        ]}
      />,
    );
    const tabOne = screen.getByRole("tab", { name: "Tab One" });
    const tabTwo = screen.getByRole("tab", { name: "Tab Two" });
    expect(tabOne).toHaveAttribute("aria-controls");
    expect(tabTwo).not.toHaveAttribute("aria-controls");
  });
});
