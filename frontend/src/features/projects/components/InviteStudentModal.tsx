/**
 * @date 2026-12-06
 * @purpose Reusable modal for sending a single project invitation from either a Project workspace or a Student profile/directory card.
 */
import { zodResolver } from "@hookform/resolvers/zod";
import { useQuery } from "@tanstack/react-query";
import { AlertCircle, Search, Send, UserPlus } from "lucide-react";
import { useEffect, useMemo, useState } from "react";
import { useForm } from "react-hook-form";
import { z } from "zod";
import {
  PROJECT_STATUSES,
  projectsApi,
  studentsApi,
  type ProjectListItemDto,
} from "@/api";
import { Avatar, Button, Modal, Select } from "@/components/ui";
import { useAuth } from "@/features/auth";
import { useDebouncedValue } from "@/hooks/useDebouncedValue";
import { queryKeys } from "@/lib/queryKeys";
import { useSendInvitationMutation } from "../hooks/useInvitationHooks";

const ROLE_PRESETS = [
  "Member",
  "Frontend Developer",
  "Backend Developer",
  "Full-Stack Engineer",
  "AI / ML Engineer",
  "UI/UX Designer",
  "Mobile Developer",
  "Hardware / Embedded",
  "Team Lead",
] as const;

const EXPIRY_OPTIONS = [
  { value: 7, label: "7 days" },
  { value: 14, label: "14 days (default)" },
  { value: 30, label: "30 days" },
  { value: 60, label: "60 days" },
];

const inviteSchema = z.object({
  projectId: z.number().int().positive("Select a recruiting project."),
  studentId: z.number().int().positive("Select a student to invite."),
  proposedRole: z
    .string()
    .trim()
    .min(1, "Proposed role is required.")
    .max(60, "Proposed role must be 60 characters or fewer."),
  message: z
    .string()
    .max(500, "Message must be 500 characters or fewer.")
    .optional(),
  expiresInDays: z.number().int().min(1).max(90),
});

type InviteFormValues = z.infer<typeof inviteSchema>;

export interface InviteTargetStudent {
  studentId: number;
  fullName: string;
  subtitle?: string;
  photoUrl?: string | null;
}

export interface InviteStudentModalProps {
  open: boolean;
  onClose: () => void;
  /** Lock the invitation to a specific project (used from Project workspace / Recommended Candidates). */
  projectId?: number;
  projectTitle?: string;
  /** Lock the invitation to a specific student (used from Candidate card / Student profile / Re-invite). */
  targetStudent?: InviteTargetStudent | null;
  defaultProposedRole?: string;
  defaultMessage?: string;
  onSuccess?: () => void;
}

export function InviteStudentModal({
  open,
  onClose,
  projectId: fixedProjectId,
  projectTitle: fixedProjectTitle,
  targetStudent,
  defaultProposedRole = "Member",
  defaultMessage = "",
  onSuccess,
}: InviteStudentModalProps) {
  const { user } = useAuth();
  const [studentSearch, setStudentSearch] = useState("");
  const debouncedSearch = useDebouncedValue(studentSearch, 300);
  const [selectedStudentPreview, setSelectedStudentPreview] =
    useState<InviteTargetStudent | null>(targetStudent ?? null);
  const [serverError, setServerError] = useState<string | null>(null);

  const form = useForm<InviteFormValues>({
    resolver: zodResolver(inviteSchema),
    mode: "onTouched",
    defaultValues: {
      projectId: fixedProjectId ?? 0,
      studentId: targetStudent?.studentId ?? 0,
      proposedRole: defaultProposedRole || "Member",
      message: defaultMessage,
      expiresInDays: 14,
    },
  });

  const watchedProjectId = form.watch("projectId");
  const watchedMessage = form.watch("message") ?? "";
  const watchedRole = form.watch("proposedRole");

  useEffect(() => {
    if (open) {
      setServerError(null);
      setStudentSearch("");
      setSelectedStudentPreview(targetStudent ?? null);
      form.reset({
        projectId: fixedProjectId ?? 0,
        studentId: targetStudent?.studentId ?? 0,
        proposedRole: defaultProposedRole || "Member",
        message: defaultMessage,
        expiresInDays: 14,
      });
    }
  }, [open, fixedProjectId, targetStudent, defaultProposedRole, defaultMessage, form]);

  // Fetch creator's recruiting projects when opened from a student profile / directory card.
  const myProjectsQuery = useQuery({
    queryKey: queryKeys.projects.list({
      status: PROJECT_STATUSES.Recruiting,
      page: 1,
      pageSize: 50,
    }),
    queryFn: ({ signal }) =>
      projectsApi.list({ status: PROJECT_STATUSES.Recruiting, page: 1, pageSize: 50 }, signal),
    enabled: open && !fixedProjectId && Boolean(user?.studentId),
    staleTime: 30_000,
  });

  const ownedRecruitingProjects = useMemo<ProjectListItemDto[]>(() => {
    if (!user?.studentId) return [];
    return (myProjectsQuery.data?.items ?? []).filter(
      (p) => p.creatorId === user.studentId && p.teamSize < p.maxTeamSize,
    );
  }, [myProjectsQuery.data?.items, user?.studentId]);

  // Auto-select the first owned recruiting project when only one exists.
  useEffect(() => {
    if (open && !fixedProjectId && ownedRecruitingProjects.length > 0 && watchedProjectId === 0) {
      const first = ownedRecruitingProjects[0];
      if (first) {
        form.setValue("projectId", first.projectId, { shouldDirty: false });
      }
    }
  }, [open, fixedProjectId, ownedRecruitingProjects, watchedProjectId, form]);

  // Student directory lookup when opened from "+ Invite student" inside a project workspace.
  const studentLookupQuery = useQuery({
    queryKey: queryKeys.students.directory({
      search: debouncedSearch.trim() || undefined,
      page: 1,
      pageSize: 8,
    }),
    queryFn: ({ signal }) =>
      studentsApi.getDirectory(
        { search: debouncedSearch.trim() || undefined, page: 1, pageSize: 8 },
        signal,
      ),
    enabled: open && !targetStudent,
    staleTime: 30_000,
  });

  const sendMutation = useSendInvitationMutation(fixedProjectId ?? watchedProjectId);

  const handleSubmit = form.handleSubmit(async (values) => {
    setServerError(null);
    try {
      await sendMutation.mutateAsync({
        studentId: values.studentId,
        proposedRole: values.proposedRole.trim(),
        message: values.message?.trim() ? values.message.trim() : null,
        expiresInDays: values.expiresInDays,
      });
      onSuccess?.();
      onClose();
    } catch (err: unknown) {
      setServerError(err instanceof Error ? err.message : "Could not send invitation.");
    }
  });

  const needsProjectPicker = !fixedProjectId;
  const needsStudentPicker = !targetStudent;
  const noEligibleProjects =
    needsProjectPicker && !myProjectsQuery.isLoading && ownedRecruitingProjects.length === 0;

  return (
    <Modal
      open={open}
      onClose={onClose}
      title={targetStudent ? `Invite ${targetStudent.fullName}` : "Invite student to project"}
      description={
        fixedProjectTitle
          ? `Reserves 1 open seat on "${fixedProjectTitle}" until accepted, declined, cancelled, or expired.`
          : "Send a formal squad proposal with a proposed role and expiration window."
      }
      size="md"
      preventClose={sendMutation.isPending}
      isDirty={form.formState.isDirty}
      footer={
        <>
          <Button
            type="button"
            variant="ghost"
            onClick={onClose}
            disabled={sendMutation.isPending}
          >
            Cancel
          </Button>
          <Button
            type="submit"
            form="invite-student-form"
            variant="primary"
            isLoading={sendMutation.isPending}
            disabled={noEligibleProjects}
            leftIcon={<Send className="size-3.5" aria-hidden="true" />}
          >
            Send invitation
          </Button>
        </>
      }
    >
      <form id="invite-student-form" onSubmit={handleSubmit} className="space-y-4">
        {serverError && (
          <div
            role="alert"
            className="flex items-start gap-2.5 rounded-xl border border-red-500/35 bg-red-500/12 p-3 text-xs text-red-200"
          >
            <AlertCircle className="mt-0.5 size-4 shrink-0 text-red-400" aria-hidden="true" />
            <span>{serverError}</span>
          </div>
        )}

        {needsProjectPicker && (
          <div className="space-y-1.5">
            {myProjectsQuery.isLoading ? (
              <p className="rounded-xl border border-white/10 bg-[#14151c] px-3 py-2.5 text-xs text-white/60">
                Loading your recruiting projects…
              </p>
            ) : noEligibleProjects ? (
              <div className="rounded-xl border border-amber-400/30 bg-amber-500/10 p-3 text-xs text-amber-200">
                You don&apos;t lead any recruiting projects with open seats right now. Create a project or open a seat to invite teammates.
              </div>
            ) : (
              <Select
                label="Project"
                value={watchedProjectId > 0 ? String(watchedProjectId) : ""}
                placeholder="Choose a recruiting project"
                options={ownedRecruitingProjects.map((p) => ({
                  value: String(p.projectId),
                  label: `${p.title} (${p.teamSize}/${p.maxTeamSize} members)`,
                }))}
                error={form.formState.errors.projectId?.message}
                onChange={(e) =>
                  form.setValue("projectId", Number(e.target.value) || 0, {
                    shouldDirty: true,
                    shouldValidate: true,
                  })
                }
              />
            )}
          </div>
        )}

        {selectedStudentPreview && (
          <div className="flex items-center justify-between gap-3 rounded-xl border border-[#d3fb52]/25 bg-[#d3fb52]/[0.06] px-3.5 py-2.5">
            <div className="flex min-w-0 items-center gap-3">
              <Avatar
                src={selectedStudentPreview.photoUrl ?? undefined}
                name={selectedStudentPreview.fullName}
                size="sm"
              />
              <div className="min-w-0">
                <p className="truncate text-sm font-semibold text-white">
                  {selectedStudentPreview.fullName}
                </p>
                {selectedStudentPreview.subtitle && (
                  <p className="truncate text-xs text-white/60">
                    {selectedStudentPreview.subtitle}
                  </p>
                )}
              </div>
            </div>
            {needsStudentPicker && (
              <button
                type="button"
                onClick={() => {
                  setSelectedStudentPreview(null);
                  form.setValue("studentId", 0, { shouldDirty: true, shouldValidate: true });
                }}
                className="shrink-0 cursor-pointer rounded-lg border border-white/15 px-2 py-1 text-[11px] font-medium text-white/75 hover:bg-white/10 hover:text-white"
              >
                Change
              </button>
            )}
          </div>
        )}

        {needsStudentPicker && !selectedStudentPreview && (
          <div className="space-y-2">
            <label className="block space-y-1.5 text-[13px] font-medium text-white/85">
              <span>Find student</span>
              <div className="relative">
                <Search
                  className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-white/40"
                  aria-hidden="true"
                />
                <input
                  type="text"
                  value={studentSearch}
                  onChange={(e) => setStudentSearch(e.target.value)}
                  placeholder="Search by student name…"
                  className="h-10 w-full rounded-xl border border-white/12 bg-[#14151c] pl-9 pr-3 text-sm text-white placeholder:text-white/35 focus:border-[#d3fb52]/60 focus:outline-none focus:ring-2 focus:ring-[#d3fb52]/30"
                />
              </div>
            </label>
            <div className="max-h-44 space-y-1 overflow-y-auto rounded-xl border border-white/10 bg-[#14151c] p-1.5">
              {studentLookupQuery.isLoading ? (
                <p className="px-3 py-4 text-center text-xs text-white/50">Searching directory…</p>
              ) : (studentLookupQuery.data?.items ?? []).filter(
                  (s) => s.studentId !== user?.studentId,
                ).length === 0 ? (
                <p className="px-3 py-4 text-center text-xs text-white/50">
                  No matching students found.
                </p>
              ) : (
                (studentLookupQuery.data?.items ?? [])
                  .filter((s) => s.studentId !== user?.studentId)
                  .map((student) => {
                    const name = `${student.firstName} ${student.lastName}`;
                    const subtitle = `${student.facultyName} · ${student.universityName} · Yr ${student.academicYear}`;
                    return (
                      <button
                        key={student.studentId}
                        type="button"
                        onClick={() => {
                          setSelectedStudentPreview({
                            studentId: student.studentId,
                            fullName: name,
                            subtitle,
                            photoUrl: student.photoUrl,
                          });
                          form.setValue("studentId", student.studentId, {
                            shouldDirty: true,
                            shouldValidate: true,
                          });
                        }}
                        className="flex w-full cursor-pointer items-center justify-between gap-2.5 rounded-lg px-2.5 py-2 text-left transition-colors hover:bg-white/[0.07]"
                      >
                        <div className="flex min-w-0 items-center gap-2.5">
                          <Avatar src={student.photoUrl ?? undefined} name={name} size="xs" />
                          <div className="min-w-0">
                            <p className="truncate text-xs font-semibold text-white">{name}</p>
                            <p className="truncate text-[11px] text-white/50">{subtitle}</p>
                          </div>
                        </div>
                        <UserPlus className="size-3.5 shrink-0 text-[#d3fb52]" aria-hidden="true" />
                      </button>
                    );
                  })
              )}
            </div>
            {form.formState.errors.studentId && (
              <p className="text-xs text-red-300">{form.formState.errors.studentId.message}</p>
            )}
          </div>
        )}

        <div className="grid gap-3 sm:grid-cols-3">
          <div className="space-y-1.5 sm:col-span-2">
            <label
              htmlFor="invite-proposed-role"
              className="block text-[13px] font-medium text-white/85"
            >
              Proposed role
            </label>
            <input
              id="invite-proposed-role"
              type="text"
              maxLength={60}
              list="invite-role-presets"
              {...form.register("proposedRole")}
              placeholder="e.g. Frontend Developer"
              className="h-10 w-full rounded-xl border border-white/12 bg-[#14151c] px-3 text-sm text-white placeholder:text-white/35 focus:border-[#d3fb52]/60 focus:outline-none focus:ring-2 focus:ring-[#d3fb52]/30"
            />
            <datalist id="invite-role-presets">
              {ROLE_PRESETS.map((preset) => (
                <option key={preset} value={preset} />
              ))}
            </datalist>
            <div className="flex flex-wrap gap-1 pt-0.5">
              {ROLE_PRESETS.slice(0, 5).map((preset) => (
                <button
                  key={preset}
                  type="button"
                  onClick={() =>
                    form.setValue("proposedRole", preset, {
                      shouldDirty: true,
                      shouldValidate: true,
                    })
                  }
                  className={`cursor-pointer rounded-full px-2 py-0.5 text-[10px] font-medium transition-colors ${
                    watchedRole === preset
                      ? "bg-[#d3fb52] text-[#14151c]"
                      : "bg-white/[0.06] text-white/65 hover:bg-white/12 hover:text-white"
                  }`}
                >
                  {preset}
                </button>
              ))}
            </div>
            {form.formState.errors.proposedRole && (
              <p className="text-xs text-red-300">{form.formState.errors.proposedRole.message}</p>
            )}
          </div>

          <Select
            label="Expires in"
            value={String(form.watch("expiresInDays"))}
            options={EXPIRY_OPTIONS.map((opt) => ({
              value: String(opt.value),
              label: opt.label,
            }))}
            onChange={(e) =>
              form.setValue("expiresInDays", Number(e.target.value) || 14, { shouldDirty: true })
            }
          />
        </div>

        <div className="space-y-1.5">
          <div className="flex items-center justify-between text-[13px]">
            <label htmlFor="invite-message" className="font-medium text-white/85">
              Personal message <span className="font-normal text-white/45">(optional)</span>
            </label>
            <span
              className={`font-mono text-[11px] tabular-nums ${
                watchedMessage.length > 460 ? "text-amber-300" : "text-white/45"
              }`}
            >
              {watchedMessage.length}/500
            </span>
          </div>
          <textarea
            id="invite-message"
            rows={4}
            maxLength={500}
            {...form.register("message")}
            placeholder="Share why they're a great fit, what you're building, and expected weekly commitment…"
            className="w-full rounded-xl border border-white/12 bg-[#14151c] p-3 text-sm text-white placeholder:text-white/35 focus:border-[#d3fb52]/60 focus:outline-none focus:ring-2 focus:ring-[#d3fb52]/30"
          />
          {form.formState.errors.message && (
            <p className="text-xs text-red-300">{form.formState.errors.message.message}</p>
          )}
        </div>
      </form>
    </Modal>
  );
}
