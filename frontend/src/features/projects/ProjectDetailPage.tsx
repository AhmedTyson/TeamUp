import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Briefcase, Check, Clock, MailOpen, X } from "lucide-react";
import { useEffect, useMemo, useState, type FormEvent } from "react";
import { Link, useNavigate, useParams, useSearchParams } from "react-router-dom";
import { toast } from "sonner";
import {
  APPLICATION_STATUSES,
  ApiClientError,
  INVITATION_STATUSES,
  PROFICIENCY_LEVELS,
  PROJECT_STATUSES,
  PROJECT_TASK_STATUSES,
  TASK_PRIORITIES,
  projectsApi,
  tasksApi,
  workspacesApi,
  type ApplicationStatus,
  type ProjectApplicationDto,
  type ProjectStatus,
  type ProjectTaskDto,
  type ProjectTaskStatus,
  type ProficiencyLevel,
  type RequiredSkillPayload,
  type TaskPriority,
} from "@/api";
import {
  Avatar,
  Button,
  ConfirmDialog,
  ErrorBanner,
  Modal,
  Select,
  Skeleton,
  SkeletonCard,
  StatusPill,
} from "@/components/ui";
import { useAuth } from "@/features/auth";
import { formatRelativeExpiry } from "@/lib/formatters";
import { ProjectInvitationsTab } from "./components/ProjectInvitationsTab";
import { ProjectRecommendedCandidatesTab } from "./components/ProjectRecommendedCandidatesTab";
import {
  useAcceptInvitationMutation,
  useRejectInvitationMutation,
} from "./hooks/useInvitationHooks";
import { meetsRequiredProficiency, PROFICIENCY_LEVEL_LIST } from "@/lib/proficiencyLevels";
import { invalidateGamification, queryKeys } from "@/lib/queryKeys";

type WorkspaceTab = "overview" | "team" | "applications" | "invitations" | "candidates" | "board";

const VALID_TABS: readonly WorkspaceTab[] = [
  "overview",
  "team",
  "applications",
  "invitations",
  "candidates",
  "board",
];

type PendingConfirmAction =
  | { kind: "deleteProject" }
  | { kind: "removeMember"; studentId: number; name: string }
  | { kind: "leaveTeam"; studentId: number }
  | { kind: "deleteTask"; taskId: number; title: string }
  | { kind: "declineInvitation"; invitationId: number };

const BASE_TABS: readonly { value: WorkspaceTab; label: string }[] = [
  { value: "overview", label: "Overview & Skills" },
  { value: "team", label: "Team" },
  { value: "applications", label: "Applications" },
  { value: "board", label: "Sprint board" },
];

const TASK_STATUSES = Object.values(PROJECT_TASK_STATUSES);
const TASK_PRIORITIES_LIST = Object.values(TASK_PRIORITIES);
const PROJECT_STATUSES_LIST = Object.values(PROJECT_STATUSES);
const PROFICIENCY_LIST = PROFICIENCY_LEVEL_LIST;

function dateInputValue(value: string | null): string {
  return value ? value.slice(0, 10) : "";
}

export function ProjectDetailPage() {
  const { id: idParam } = useParams();
  const projectId = Number(idParam);
  const navigate = useNavigate();
  const [searchParams, setSearchParams] = useSearchParams();
  const queryClient = useQueryClient();
  const { user } = useAuth();
  const rawTab = searchParams.get("tab") as WorkspaceTab | null;
  const tab: WorkspaceTab = rawTab && VALID_TABS.includes(rawTab) ? rawTab : "overview";
  const setTab = (next: WorkspaceTab) => {
    const updated = new URLSearchParams(searchParams);
    if (next === "overview") {
      updated.delete("tab");
    } else {
      updated.set("tab", next);
    }
    setSearchParams(updated, { replace: true });
  };
  const [confirmAction, setConfirmAction] = useState<PendingConfirmAction | null>(null);
  const acceptInvitation = useAcceptInvitationMutation();
  const rejectInvitation = useRejectInvitationMutation();
  const [editing, setEditing] = useState(false);
  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [maxTeamSize, setMaxTeamSize] = useState("");
  const [status, setStatus] = useState<ProjectStatus>(PROJECT_STATUSES.Recruiting);
  const [applicationMessage, setApplicationMessage] = useState("");
  const [applicationModalOpen, setApplicationModalOpen] = useState(false);
  const [requiredSkillId, setRequiredSkillId] = useState("");
  const [requiredLevel, setRequiredLevel] = useState<ProficiencyLevel>(PROFICIENCY_LEVELS.Beginner);
  const [requiredYears, setRequiredYears] = useState("");
  const [requiredIsMandatory, setRequiredIsMandatory] = useState(true);
  const [taskModalOpen, setTaskModalOpen] = useState(false);
  const [editingTask, setEditingTask] = useState<ProjectTaskDto | null>(null);
  const [taskTitle, setTaskTitle] = useState("");
  const [taskDescription, setTaskDescription] = useState("");
  const [taskDueDate, setTaskDueDate] = useState("");
  const [taskPriority, setTaskPriority] = useState<TaskPriority>(TASK_PRIORITIES.Medium);

  const validProjectId = Number.isInteger(projectId) && projectId > 0;
  const workspaceKey = queryKeys.projects.workspace(projectId);
  const workspaceQuery = useQuery({
    queryKey: workspaceKey,
    queryFn: ({ signal }) => workspacesApi.projectWorkspace(projectId, signal),
    enabled: validProjectId,
  });
  const workspace = workspaceQuery.data;
  const project = workspace?.project;
  const currentMember = project?.members.find((member) => member.studentId === user?.studentId);
  const isCreator = Boolean(workspace?.isCreator ?? (project && user && project.creatorId === user.studentId));
  const isMember = Boolean(workspace?.isMember ?? currentMember);

  useEffect(() => {
    if (!project) return;
    setTitle(project.title);
    setDescription(project.description);
    setMaxTeamSize(String(project.maxTeamSize));
    setStatus(project.status);
  }, [project]);

  const invalidateProjectData = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: workspaceKey }),
      queryClient.invalidateQueries({ queryKey: queryKeys.projects.detail(projectId) }),
      queryClient.invalidateQueries({ queryKey: queryKeys.projects.recommendations(projectId) }),
      queryClient.invalidateQueries({ queryKey: queryKeys.projects.all }),
      queryClient.invalidateQueries({ queryKey: queryKeys.dashboards.all }),
    ]);
  };

  const updateProject = useMutation({
    mutationFn: () =>
      projectsApi.update(projectId, {
        title: title.trim(),
        description: description.trim(),
        maxTeamSize: Number(maxTeamSize),
        status,
      }),
    onSuccess: async (updated) => {
      await invalidateProjectData();
      setEditing(false);
      if (project?.status !== PROJECT_STATUSES.Completed && updated.status === PROJECT_STATUSES.Completed) {
        await invalidateGamification(queryClient, user?.studentId);
        toast.success("+50 XP awarded!");
      } else {
        toast.success("Project updated.");
      }
    },
    onError: (error) => toast.error(error instanceof Error ? error.message : "Could not update project."),
  });

  const deleteProject = useMutation({
    mutationFn: () => projectsApi.remove(projectId),
    onSuccess: () => {
      toast.success("Project deleted.");
      navigate("/projects");
    },
    onError: (error) => toast.error(error instanceof Error ? error.message : "Could not delete project."),
  });

  const setRequiredSkill = useMutation({
    mutationFn: ({
      skillId,
      payload,
    }: {
      skillId: number;
      payload: RequiredSkillPayload;
    }) => projectsApi.setRequiredSkill(projectId, skillId, payload),
    onSuccess: async () => {
      setRequiredSkillId("");
      setRequiredYears("");
      await invalidateProjectData();
      toast.success("Required skill updated.");
    },
    onError: (error) => toast.error(error instanceof Error ? error.message : "Could not update required skill."),
  });
  const removeRequiredSkill = useMutation({
    mutationFn: (skillId: number) => projectsApi.removeRequiredSkill(projectId, skillId),
    onSuccess: invalidateProjectData,
    onError: (error) => toast.error(error instanceof Error ? error.message : "Could not remove required skill."),
  });

  const updateMemberRole = useMutation({
    mutationFn: ({ studentId, role }: { studentId: number; role: string }) =>
      projectsApi.updateMemberRole(projectId, studentId, role),
    onSuccess: invalidateProjectData,
    onError: (error) => toast.error(error instanceof Error ? error.message : "Could not update member role."),
  });
  const removeMember = useMutation({
    mutationFn: (studentId: number) => projectsApi.removeMember(projectId, studentId),
    onSuccess: async () => {
      await invalidateProjectData();
      toast.success("Member removed. Their task assignments were cleared.");
    },
    onError: (error) => toast.error(error instanceof Error ? error.message : "Could not remove member."),
  });

  const apply = useMutation({
    mutationFn: () => projectsApi.apply(projectId, applicationMessage.trim()),
    onSuccess: async () => {
      setApplicationMessage("");
      await invalidateProjectData();
      toast.success("Your application was sent.");
    },
    onError: (error) => toast.error(error instanceof Error ? error.message : "Could not apply to this project."),
  });
  const updateApplication = useMutation({
    mutationFn: ({ appId, nextStatus }: { appId: number; nextStatus: Extract<ApplicationStatus, "Accepted" | "Rejected"> }) =>
      projectsApi.updateApplication(projectId, appId, nextStatus),
    onSuccess: invalidateProjectData,
    onError: (error) => {
      if (error instanceof ApiClientError && error.isConflict) {
        toast.error("The team is full. Refresh the project before accepting another applicant.");
        void invalidateProjectData();
        return;
      }
      toast.error(error instanceof Error ? error.message : "Could not update application.");
    },
  });
  const withdraw = useMutation({
    mutationFn: (appId: number) => projectsApi.withdrawApplication(projectId, appId),
    onSuccess: invalidateProjectData,
    onError: (error) => toast.error(error instanceof Error ? error.message : "Could not withdraw application."),
  });

  const invalidateTasks = async () => {
    await queryClient.invalidateQueries({ queryKey: workspaceKey });
  };
  const saveTask = useMutation({
    mutationFn: async () => {
      const payload = {
        title: taskTitle.trim(),
        description: taskDescription.trim() || null,
        dueDate: taskDueDate ? new Date(`${taskDueDate}T23:59:59`).toISOString() : null,
        priority: taskPriority,
      };
      if (editingTask) {
        return tasksApi.update(editingTask.taskId, { ...payload, status: editingTask.status });
      }
      return tasksApi.createForProject(projectId, payload);
    },
    onSuccess: async () => {
      setTaskModalOpen(false);
      await invalidateTasks();
      toast.success(editingTask ? "Task updated." : "Task created.");
    },
    onError: (error) => toast.error(error instanceof Error ? error.message : "Could not save task."),
  });
  const updateTask = useMutation({
    mutationFn: ({ task, nextStatus }: { task: ProjectTaskDto; nextStatus: ProjectTaskStatus }) =>
      tasksApi.update(task.taskId, {
        title: task.title,
        description: task.description,
        dueDate: task.dueDate,
        priority: task.priority,
        status: nextStatus,
      }),
    onSuccess: async (updated, variables) => {
      await invalidateTasks();
      if (variables.task.status !== PROJECT_TASK_STATUSES.Done && updated.status === PROJECT_TASK_STATUSES.Done) {
        await invalidateGamification(queryClient, user?.studentId);
        toast.success("+50 XP awarded!");
      }
    },
    onError: (error) => toast.error(error instanceof Error ? error.message : "Could not move task."),
  });
  const deleteTask = useMutation({
    mutationFn: (taskId: number) => tasksApi.remove(taskId),
    onSuccess: async () => {
      await invalidateTasks();
      toast.success("Task deleted.");
    },
    onError: (error) => toast.error(error instanceof Error ? error.message : "Could not delete task."),
  });
  const assignTask = useMutation({
    mutationFn: ({ taskId, studentId }: { taskId: number; studentId: number }) =>
      tasksApi.assign(taskId, studentId),
    onSuccess: invalidateTasks,
    onError: (error) => toast.error(error instanceof Error ? error.message : "Could not assign task."),
  });
  const unassignTask = useMutation({
    mutationFn: (taskId: number) => tasksApi.unassign(taskId),
    onSuccess: invalidateTasks,
    onError: (error) => toast.error(error instanceof Error ? error.message : "Could not unassign task."),
  });

  const creatorApplications = workspace?.applications ?? [];
  const projectTasks = workspace?.tasks ?? [];
  const tasksByStatus = useMemo(() => {
    const groups = new Map<ProjectTaskStatus, ProjectTaskDto[]>(
      TASK_STATUSES.map((item) => [item, []]),
    );
    for (const task of projectTasks) {
      groups.get(task.status)?.push(task);
    }
    return groups;
  }, [projectTasks]);
  const myApplication = isCreator
    ? creatorApplications.find((application) => application.studentId === user?.studentId)
    : (workspace?.myApplication ?? undefined);
  const myInvitation = workspace?.myInvitation ?? null;
  const hasActivePendingInvitation = Boolean(
    myInvitation &&
      myInvitation.status === INVITATION_STATUSES.Pending &&
      !myInvitation.isExpired,
  );
  const pendingInvitationCount = workspace?.pendingInvitationCount ?? 0;
  const unreservedSeats = Math.max(
    0,
    (project?.maxTeamSize ?? 0) - (project?.teamSize ?? 0) - pendingInvitationCount,
  );
  const activeTab: WorkspaceTab =
    !isCreator && (tab === "invitations" || tab === "candidates") ? "overview" : tab;
  const availableSkills = (workspace?.availableSkills ?? []).filter(
    (skill) => !(project?.requiredSkills ?? []).some((required) => required.skillId === skill.skillId),
  );
  const claimedSkillsById = new Map((workspace?.mySkills ?? []).map((skill) => [skill.skillId, skill]));

  const openNewTask = () => {
    setEditingTask(null);
    setTaskTitle("");
    setTaskDescription("");
    setTaskDueDate("");
    setTaskPriority(TASK_PRIORITIES.Medium);
    setTaskModalOpen(true);
  };
  const openEditTask = (task: ProjectTaskDto) => {
    setEditingTask(task);
    setTaskTitle(task.title);
    setTaskDescription(task.description ?? "");
    setTaskDueDate(dateInputValue(task.dueDate));
    setTaskPriority(task.priority);
    setTaskModalOpen(true);
  };
  const submitTask = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!taskTitle.trim()) return;
    saveTask.mutate();
  };

  if (!validProjectId) {
    return <p role="alert" className="text-sm text-red-300">Invalid project ID.</p>;
  }
  if (workspaceQuery.isLoading) {
    return (
      <div className="space-y-6" role="status" aria-label="Loading project workspace">
        <Skeleton className="h-48 w-full rounded-3xl" />
        <Skeleton className="h-11 w-full rounded-xl" />
        <div className="grid gap-5 lg:grid-cols-[1.4fr_1fr]">
          <SkeletonCard />
          <SkeletonCard />
        </div>
      </div>
    );
  }
  if (workspaceQuery.isError || !project) {
    return <ErrorBanner error={workspaceQuery.error} onRetry={() => void workspaceQuery.refetch()} />;
  }

  return (
    <div className="space-y-6">
      <header className="rounded-3xl border border-white/10 bg-[#1b1d26] p-5 sm:p-8">
        <Link to="/projects" className="text-xs font-medium text-white/50 hover:text-[#d3fb52]">← All projects</Link>
        <div className="mt-4 flex flex-wrap items-start justify-between gap-4">
          <div className="max-w-3xl">
            <div className="flex flex-wrap items-center gap-2">
              <StatusPill status={project.status} />
              <span className="text-xs text-white/45">
                Created by{" "}
                <Link
                  to={`/students/${project.creatorId}`}
                  className="font-semibold text-white/80 transition-colors hover:text-[#d3fb52]"
                >
                  {project.creatorName}
                </Link>
              </span>
            </div>
            <h1 className="mt-3 text-3xl font-bold text-white">{project.title}</h1>
            <p className="mt-3 whitespace-pre-wrap text-sm leading-relaxed text-white/60">{project.description}</p>
            <p className="mt-4 text-xs text-white/45">
              {project.teamSize} of {project.maxTeamSize} team members
              {isCreator && pendingInvitationCount > 0 && (
                <span className="ml-2 text-amber-300">
                  · {pendingInvitationCount} reserved by pending{" "}
                  {pendingInvitationCount === 1 ? "invite" : "invites"}
                </span>
              )}
            </p>
          </div>
          {isCreator && (
            <div className="flex flex-wrap gap-2">
              <Button variant="outline" onClick={() => setEditing((current) => !current)}>{editing ? "Cancel edit" : "Edit project"}</Button>
              <Button variant="danger" onClick={() => setConfirmAction({ kind: "deleteProject" })} isLoading={deleteProject.isPending}>Delete</Button>
            </div>
          )}
        </div>
        {editing && isCreator && (
          <form
            className="mt-6 grid gap-3 border-t border-white/10 pt-5 md:grid-cols-2"
            onSubmit={(event) => {
              event.preventDefault();
              if (!title.trim() || !description.trim() || !Number.isInteger(Number(maxTeamSize)) || Number(maxTeamSize) < 1) {
                toast.error("Enter a title, description, and team size of at least one.");
                return;
              }
              updateProject.mutate();
            }}
          >
            <label className="space-y-1 text-xs text-white/60">Title<input value={title} onChange={(event) => setTitle(event.target.value)} className="h-10 w-full rounded-lg border border-white/10 bg-[#14151c] px-3 text-sm text-white" /></label>
            <label className="space-y-1 text-xs text-white/60">Maximum team size<input type="number" min="1" value={maxTeamSize} onChange={(event) => setMaxTeamSize(event.target.value)} className="h-10 w-full rounded-lg border border-white/10 bg-[#14151c] px-3 text-sm text-white" /></label>
            <label className="space-y-1 text-xs text-white/60 md:col-span-2">Description<textarea rows={3} value={description} onChange={(event) => setDescription(event.target.value)} className="w-full rounded-lg border border-white/10 bg-[#14151c] p-3 text-sm text-white" /></label>
            <Select
              label="Project status"
              value={status}
              options={PROJECT_STATUSES_LIST.map((item) => ({ value: item, label: item }))}
              onChange={(event) => setStatus(event.target.value as ProjectStatus)}
            />
            <div className="flex items-end justify-end"><Button type="submit" isLoading={updateProject.isPending}>Save project</Button></div>
          </form>
        )}
      </header>

      <nav className="no-scrollbar flex items-center gap-1.5 overflow-x-auto border-b border-white/10" aria-label="Project sections">
        {(isCreator
          ? [
              ...BASE_TABS.slice(0, 3),
              {
                value: "invitations" as const,
                label: "Invitations",
                badge: pendingInvitationCount > 0 ? pendingInvitationCount : undefined,
              },
              { value: "candidates" as const, label: "Recommended candidates" },
              ...BASE_TABS.slice(3),
            ]
          : BASE_TABS
        ).map((item) => {
          const badge = "badge" in item ? item.badge : undefined;
          return (
            <button
              key={item.value}
              type="button"
              aria-current={activeTab === item.value ? "page" : undefined}
              onClick={() => setTab(item.value)}
              className={`inline-flex shrink-0 cursor-pointer items-center gap-2 border-b-2 px-4 py-3 text-sm font-medium transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-[#d3fb52] ${activeTab === item.value ? "border-[#d3fb52] text-[#d3fb52]" : "border-transparent text-white/55 hover:text-white"}`}
            >
              <span>{item.label}</span>
              {badge !== undefined && (
                <span
                  className={`rounded-full px-1.5 py-0.5 font-mono text-[11px] font-bold tabular-nums ${activeTab === item.value ? "bg-[#d3fb52]/20 text-[#d3fb52]" : "bg-amber-400/20 text-amber-200"}`}
                >
                  {badge}
                </span>
              )}
            </button>
          );
        })}
      </nav>

      {activeTab === "overview" && (
        <section className="grid gap-5 lg:grid-cols-[1.4fr_1fr]">
          <div className="rounded-2xl border border-white/10 bg-[#1b1d26] p-5">
            <h2 className="text-lg font-semibold text-white">Required skills</h2>
            <div className="mt-4 flex flex-wrap gap-2">
              {project.requiredSkills.map((skill) => {
                const claimedSkill = claimedSkillsById.get(skill.skillId);
                const meetsLevel = claimedSkill
                  ? meetsRequiredProficiency(claimedSkill.proficiencyLevel, skill.requiredLevel)
                  : false;
                const savedYears = skill.requiredYearsOfExperience ?? null;

                return (
                  <div key={skill.skillId} className="flex flex-wrap items-center gap-2 rounded-xl bg-[#14151c] px-3 py-2 text-xs text-white/80">
                    <span className="font-medium text-white">{skill.name}</span>
                    {user && (
                      <span
                        className={
                          meetsLevel
                            ? "rounded-full bg-[#d3fb52]/10 px-2 py-0.5 text-[#d3fb52]"
                            : claimedSkill
                              ? "rounded-full bg-amber-500/15 px-2 py-0.5 text-amber-300"
                              : "rounded-full bg-white/5 px-2 py-0.5 text-white/40"
                        }
                      >
                        {meetsLevel
                          ? `Meets level (${claimedSkill?.proficiencyLevel})`
                          : claimedSkill
                            ? `Below level (${claimedSkill.proficiencyLevel})`
                            : "Not claimed"}
                      </span>
                    )}
                    {isCreator ? (
                      <>
                        <select
                          aria-label={`Required level for ${skill.name}`}
                          value={skill.requiredLevel}
                          onChange={(event) => setRequiredSkill.mutate({
                            skillId: skill.skillId,
                            payload: {
                              requiredLevel: event.target.value as ProficiencyLevel,
                              isMandatory: skill.isMandatory,
                              requiredYearsOfExperience: savedYears,
                            },
                          })}
                          className="rounded-lg border border-white/10 bg-[#1b1d26] px-2 py-1 text-xs text-white"
                        >
                          {PROFICIENCY_LIST.map((item) => <option key={item} value={item}>{item}</option>)}
                        </select>
                        <input
                          key={`${skill.skillId}-${savedYears ?? "none"}`}
                          type="number"
                          min="0"
                          max="50"
                          step="0.5"
                          placeholder="Any yrs"
                          aria-label={`Required years for ${skill.name}`}
                          defaultValue={savedYears ?? ""}
                          onBlur={(event) => {
                            const raw = event.target.value.trim();
                            const nextYears = raw === "" ? null : Number(raw);
                            if (nextYears === savedYears) return;
                            if (nextYears !== null && (!Number.isFinite(nextYears) || nextYears < 0 || nextYears > 50)) {
                              toast.error("Required years of experience must be between 0 and 50.");
                              return;
                            }
                            setRequiredSkill.mutate({
                              skillId: skill.skillId,
                              payload: {
                                requiredLevel: skill.requiredLevel,
                                isMandatory: skill.isMandatory,
                                requiredYearsOfExperience: nextYears,
                              },
                            });
                          }}
                          className="w-20 rounded-lg border border-white/10 bg-[#1b1d26] px-2 py-1 text-xs text-white placeholder:text-white/35"
                        />
                        <label className="inline-flex items-center gap-1 text-white/55">
                          <input
                            type="checkbox"
                            checked={skill.isMandatory}
                            onChange={(event) => setRequiredSkill.mutate({
                              skillId: skill.skillId,
                              payload: {
                                requiredLevel: skill.requiredLevel,
                                isMandatory: event.target.checked,
                                requiredYearsOfExperience: savedYears,
                              },
                            })}
                          />
                          Mandatory
                        </label>
                        <button type="button" aria-label={`Remove ${skill.name}`} className="text-red-300" onClick={() => removeRequiredSkill.mutate(skill.skillId)}>×</button>
                      </>
                    ) : (
                      <div className="flex flex-wrap items-center gap-1.5">
                        <StatusPill status={skill.requiredLevel} showDot={false} className="px-2 py-0.5 text-[10px]" />
                        {savedYears !== null && (
                          <span className="text-white/60">{savedYears}+ yrs</span>
                        )}
                        <span className={skill.isMandatory ? "text-[#d3fb52]" : "text-white/45"}>
                          · {skill.isMandatory ? "Mandatory" : "Preferred"}
                        </span>
                      </div>
                    )}
                  </div>
                );
              })}
              {project.requiredSkills.length === 0 && <p className="text-sm text-white/50">No skills added yet.</p>}
            </div>
            {isCreator && (
              <div className="mt-5 grid gap-3 border-t border-white/10 pt-4 sm:grid-cols-3">
                <Select
                  label="Add a required skill"
                  value={requiredSkillId}
                  placeholder="Choose skill"
                  options={availableSkills.map((skill) => ({ value: skill.skillId, label: skill.name }))}
                  onChange={(event) => setRequiredSkillId(event.target.value)}
                />
                <Select label="Required proficiency" value={requiredLevel} options={PROFICIENCY_LIST.map((item) => ({ value: item, label: item }))} onChange={(event) => setRequiredLevel(event.target.value as ProficiencyLevel)} />
                <label className="space-y-1.5 text-[13px] font-medium text-white/85">
                  <span>Min years (optional)</span>
                  <input
                    type="number"
                    min="0"
                    max="50"
                    step="0.5"
                    placeholder="Any"
                    value={requiredYears}
                    onChange={(event) => setRequiredYears(event.target.value)}
                    className="h-10 w-full rounded-xl border border-white/12 bg-[#14151c] px-3 text-sm text-white placeholder:text-white/35"
                  />
                </label>
                <label className="inline-flex items-center gap-2 text-sm text-white/70 sm:col-span-2"><input type="checkbox" checked={requiredIsMandatory} onChange={(event) => setRequiredIsMandatory(event.target.checked)} /> Mandatory</label>
                <div className="flex items-center justify-end"><Button size="sm" disabled={!requiredSkillId} isLoading={setRequiredSkill.isPending} onClick={() => {
                  const trimmed = requiredYears.trim();
                  const parsedYears = trimmed === "" ? null : Number(trimmed);
                  if (parsedYears !== null && (!Number.isFinite(parsedYears) || parsedYears < 0 || parsedYears > 50)) {
                    toast.error("Required years of experience must be between 0 and 50.");
                    return;
                  }
                  setRequiredSkill.mutate({
                    skillId: Number(requiredSkillId),
                    payload: { requiredLevel, isMandatory: requiredIsMandatory, requiredYearsOfExperience: parsedYears },
                  });
                }}>Add skill</Button></div>
              </div>
            )}
          </div>
          <div className="rounded-2xl border border-white/10 bg-[#1b1d26] p-5">
            <h2 className="text-lg font-semibold text-white">Join the project</h2>
            {isMember ? (
              <p className="mt-3 text-sm text-white/60">You are on this team as <strong className="text-white">{currentMember?.role ?? "Member"}</strong>.</p>
            ) : hasActivePendingInvitation && myInvitation ? (
              <div className="mt-3 space-y-3 rounded-xl border border-[#d3fb52]/35 bg-[#d3fb52]/[0.07] p-4">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="inline-flex items-center gap-1.5 text-xs font-bold text-[#d3fb52]">
                    <MailOpen className="size-3.5" aria-hidden="true" />
                    You&apos;re invited to join!
                  </span>
                  <span className="inline-flex items-center gap-1 rounded-full bg-[#14151c] px-2 py-0.5 text-[11px] font-medium text-white/85">
                    <Briefcase className="size-3 text-[#d3fb52]" aria-hidden="true" />
                    {myInvitation.proposedRole || "Member"}
                  </span>
                </div>
                {myInvitation.message && (
                  <p className="text-xs italic leading-relaxed text-white/80">
                    &ldquo;{myInvitation.message}&rdquo;
                  </p>
                )}
                {formatRelativeExpiry(myInvitation.expiresAt, myInvitation.isExpired) && (
                  <p className="inline-flex items-center gap-1 text-[11px] text-amber-200/90">
                    <Clock className="size-3" aria-hidden="true" />
                    {formatRelativeExpiry(myInvitation.expiresAt, myInvitation.isExpired)}
                  </p>
                )}
                <div className="flex flex-wrap items-center gap-2 pt-1">
                  <Button
                    size="sm"
                    variant="primary"
                    isLoading={acceptInvitation.isPending}
                    disabled={rejectInvitation.isPending}
                    leftIcon={<Check className="size-3.5" aria-hidden="true" />}
                    onClick={() => acceptInvitation.mutate(myInvitation.invitationId)}
                  >
                    Accept &amp; join
                  </Button>
                  <Button
                    size="sm"
                    variant="outline"
                    isLoading={rejectInvitation.isPending}
                    disabled={acceptInvitation.isPending}
                    leftIcon={<X className="size-3.5" aria-hidden="true" />}
                    onClick={() =>
                      setConfirmAction({
                        kind: "declineInvitation",
                        invitationId: myInvitation.invitationId,
                      })
                    }
                  >
                    Decline
                  </Button>
                </div>
                <Link
                  to="/projects/invitations"
                  className="inline-block text-xs font-semibold text-[#d3fb52] hover:underline"
                >
                  View all my invitations →
                </Link>
              </div>
            ) : project.status !== PROJECT_STATUSES.Recruiting ? (
              <p className="mt-3 text-sm text-white/55">This project is not currently recruiting.</p>
            ) : myApplication?.status === APPLICATION_STATUSES.Pending ? (
              <div className="mt-3 space-y-3">
                <p className="text-sm text-white/60">Your application is pending review.</p>
                <Button size="sm" variant="outline" isLoading={withdraw.isPending} onClick={() => withdraw.mutate(myApplication.applicationId)}>Withdraw application</Button>
              </div>
            ) : myApplication?.status === APPLICATION_STATUSES.Accepted ? (
              <p className="mt-3 text-sm text-[#d3fb52]">Your application was accepted.</p>
            ) : (
              <div className="mt-3 space-y-3">
                <Button onClick={() => setApplicationModalOpen(true)} disabled={project.teamSize >= project.maxTeamSize}>Apply to join</Button>
                {project.teamSize >= project.maxTeamSize && <p className="text-xs text-amber-200">This team has reached its capacity.</p>}
                {project.teamSize < project.maxTeamSize && unreservedSeats === 0 && pendingInvitationCount > 0 && (
                  <p className="text-xs text-amber-200/80">
                    Remaining seats are currently reserved by pending invitations; applications are still queued for review.
                  </p>
                )}
              </div>
            )}
          </div>
        </section>
      )}

      {activeTab === "team" && (
        <section className="space-y-4">
          <h2 className="text-xl font-semibold text-white">Team roster</h2>
          {project.members.map((member) => (
            <article key={member.studentId} className="flex flex-wrap items-center justify-between gap-4 rounded-2xl border border-white/10 bg-[#1b1d26] p-4">
              <Link to={`/students/${member.studentId}`} className="flex items-center gap-3 hover:opacity-80">
                <Avatar name={`${member.firstName} ${member.lastName}`} size="md" />
                <span><strong className="block text-sm text-white">{member.firstName} {member.lastName}</strong><span className="text-xs text-white/50">{member.role}</span></span>
              </Link>
              <div className="flex items-center gap-2">
                {isCreator && member.studentId !== project.creatorId && (
                  <>
                    <select
                      aria-label={`Role for ${member.firstName} ${member.lastName}`}
                      value={member.role}
                      onChange={(event) => updateMemberRole.mutate({ studentId: member.studentId, role: event.target.value })}
                      className="h-9 rounded-lg border border-white/10 bg-[#14151c] px-2 text-sm text-white"
                    >
                      {[member.role, "Member", "Lead"].filter((item, index, list) => list.indexOf(item) === index).map((role) => <option key={role} value={role}>{role}</option>)}
                    </select>
                    <Button
                      size="sm"
                      variant="danger"
                      onClick={() =>
                        setConfirmAction({
                          kind: "removeMember",
                          studentId: member.studentId,
                          name: `${member.firstName} ${member.lastName}`,
                        })
                      }
                    >
                      Remove
                    </Button>
                  </>
                )}
                {!isCreator && member.studentId === user?.studentId && (
                  <Button
                    size="sm"
                    variant="outline"
                    onClick={() =>
                      setConfirmAction({ kind: "leaveTeam", studentId: member.studentId })
                    }
                  >
                    Leave team
                  </Button>
                )}
              </div>
            </article>
          ))}
          {project.members.length === 0 && <p className="text-sm text-white/55">No team members yet.</p>}
        </section>
      )}

      {activeTab === "applications" && (
        <section className="space-y-4">
          <div>
            <h2 className="text-xl font-semibold text-white">{isCreator ? "Applicant queue" : "Your application"}</h2>
            <p className="mt-1 text-sm text-white/50">{isCreator ? "Review applicants and manage team capacity." : "Track your request to join this team."}</p>
          </div>
          {isCreator &&
            creatorApplications.map((application) => (
              <ApplicationRow
                key={application.applicationId}
                application={application}
                canReview
                isBusy={updateApplication.isPending || withdraw.isPending}
                onStatus={(nextStatus) => updateApplication.mutate({ appId: application.applicationId, nextStatus })}
                onWithdraw={() => withdraw.mutate(application.applicationId)}
              />
            ))}
          {isCreator && creatorApplications.length === 0 && (
            <p className="rounded-xl border border-dashed border-white/15 p-5 text-sm text-white/55">No applications yet.</p>
          )}
          {!isCreator && myApplication && (
            <ApplicationRow
              application={myApplication}
              canReview={false}
              isBusy={withdraw.isPending}
              onWithdraw={() => withdraw.mutate(myApplication.applicationId)}
            />
          )}
          {!isCreator && !myApplication && (
            <p className="rounded-xl border border-dashed border-white/15 p-5 text-sm text-white/55">You have not applied to this project.</p>
          )}
        </section>
      )}

      {activeTab === "invitations" && isCreator && (
        <ProjectInvitationsTab
          projectId={project.projectId}
          projectTitle={project.title}
          projectStatus={project.status}
          teamSize={project.teamSize}
          maxTeamSize={project.maxTeamSize}
          initialInvitations={workspace?.invitations}
        />
      )}

      {activeTab === "candidates" && isCreator && (
        <ProjectRecommendedCandidatesTab
          projectId={project.projectId}
          projectTitle={project.title}
          projectStatus={project.status}
          teamSize={project.teamSize}
          maxTeamSize={project.maxTeamSize}
          pendingInvitationCount={pendingInvitationCount}
          hasRequiredSkills={project.requiredSkills.length > 0}
        />
      )}

      {activeTab === "board" && (
        <section className="space-y-4">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div><h2 className="text-xl font-semibold text-white">Sprint board</h2><p className="mt-1 text-sm text-white/50">Move tasks through the sprint with the status menu.</p></div>
            {isMember && <Button onClick={openNewTask}>Create task</Button>}
          </div>
          {!isMember && <p className="rounded-xl border border-white/10 p-5 text-sm text-white/55">Only project members can view the sprint board.</p>}
          {isMember && (
            <div className="grid gap-4 xl:grid-cols-4">
              {TASK_STATUSES.map((taskStatus) => (
                <div key={taskStatus} className="min-w-0 rounded-2xl border border-white/10 bg-[#1b1d26] p-3">
                  <div className="mb-3 flex items-center justify-between px-1">
                    <h3 className="text-sm font-semibold text-white">{taskStatus}</h3>
                    <span className="rounded-full bg-white/10 px-2 py-0.5 text-xs text-white/60">{tasksByStatus.get(taskStatus)?.length ?? 0}</span>
                  </div>
                  <div className="space-y-3">
                    {(tasksByStatus.get(taskStatus) ?? []).map((task) => {
                      const overdue = task.dueDate && new Date(task.dueDate).getTime() < Date.now() && task.status !== PROJECT_TASK_STATUSES.Done;
                      return (
                        <article key={task.taskId} className="rounded-xl border border-white/10 bg-[#14151c] p-3">
                          <div className="flex items-start justify-between gap-2">
                            <h4 className="text-sm font-semibold text-white">{task.title}</h4>
                            <StatusPill status={task.priority} showDot={false} className="px-2 py-0.5 text-[10px]" />
                          </div>
                          {task.description && <p className="mt-2 text-xs text-white/50">{task.description}</p>}
                          {task.dueDate && <p className={`mt-2 text-xs ${overdue ? "font-semibold text-red-300" : "text-white/45"}`}>{overdue ? "Overdue · " : "Due · "}{new Date(task.dueDate).toLocaleDateString()}</p>}
                          <div className="mt-2 flex items-center gap-2 text-xs text-white/50">
                            {task.assignedStudentId && task.assignedStudentName ? (
                              <Link
                                to={`/students/${task.assignedStudentId}`}
                                className="inline-flex items-center gap-2 font-medium text-white/80 transition-colors hover:text-[#d3fb52]"
                              >
                                <Avatar name={task.assignedStudentName} size="xs" />
                                <span>Assignee: {task.assignedStudentName}</span>
                              </Link>
                            ) : (
                              <span>Assignee: Unassigned</span>
                            )}
                          </div>
                          <div className="mt-3 space-y-2">
                            {(isCreator || task.assignedStudentId === user?.studentId || !task.assignedStudentId) && (
                              <Select
                                label={`Move ${task.title}`}
                                value={task.status}
                                options={TASK_STATUSES.map((item) => ({ value: item, label: item }))}
                                onChange={(event) => updateTask.mutate({ task, nextStatus: event.target.value as ProjectTaskStatus })}
                              />
                            )}
                            {isCreator && (
                              <>
                                <Select
                                  aria-label={`Assignee for ${task.title}`}
                                  label="Assign to member"
                                  value={task.assignedStudentId ?? ""}
                                  placeholder="Unassigned"
                                  options={project.members.map((member) => ({ value: member.studentId, label: `${member.firstName} ${member.lastName}` }))}
                                  onChange={(event) => {
                                    const nextId = Number(event.target.value);
                                    if (event.target.value && project.members.some((member) => member.studentId === nextId)) {
                                      assignTask.mutate({ taskId: task.taskId, studentId: nextId });
                                    } else {
                                      unassignTask.mutate(task.taskId);
                                    }
                                  }}
                                />
                                <div className="flex justify-between gap-2">
                                  <Button size="sm" variant="ghost" onClick={() => openEditTask(task)}>Edit</Button>
                                  <Button
                                    size="sm"
                                    variant="ghost"
                                    className="text-red-300"
                                    onClick={() =>
                                      setConfirmAction({
                                        kind: "deleteTask",
                                        taskId: task.taskId,
                                        title: task.title,
                                      })
                                    }
                                  >
                                    Delete
                                  </Button>
                                </div>
                              </>
                            )}
                            {!isCreator && (
                              <div className="flex justify-end">
                                <Button size="sm" variant="ghost" onClick={() => openEditTask(task)}>Edit</Button>
                              </div>
                            )}
                          </div>
                        </article>
                      );
                    })}
                    {(tasksByStatus.get(taskStatus)?.length ?? 0) === 0 && <p className="rounded-lg border border-dashed border-white/10 p-3 text-center text-xs text-white/35">No tasks</p>}
                  </div>
                </div>
              ))}
            </div>
          )}
        </section>
      )}

      <Modal open={taskModalOpen} onClose={() => setTaskModalOpen(false)} title={editingTask ? "Edit sprint task" : "Create sprint task"}>
        <form className="space-y-4" onSubmit={submitTask}>
          <label className="block space-y-1.5 text-sm text-white/75">Title<input required value={taskTitle} onChange={(event) => setTaskTitle(event.target.value)} className="h-10 w-full rounded-xl border border-white/10 bg-[#14151c] px-3 text-white" /></label>
          <label className="block space-y-1.5 text-sm text-white/75">Description<textarea rows={3} value={taskDescription} onChange={(event) => setTaskDescription(event.target.value)} className="w-full rounded-xl border border-white/10 bg-[#14151c] p-3 text-white" /></label>
          <label className="block space-y-1.5 text-sm text-white/75">Due date<input type="date" value={taskDueDate} onChange={(event) => setTaskDueDate(event.target.value)} className="h-10 w-full rounded-xl border border-white/10 bg-[#14151c] px-3 text-white" /></label>
          <Select label="Priority" value={taskPriority} options={TASK_PRIORITIES_LIST.map((item) => ({ value: item, label: item }))} onChange={(event) => setTaskPriority(event.target.value as TaskPriority)} />
          <div className="flex justify-end gap-2"><Button type="button" variant="ghost" onClick={() => setTaskModalOpen(false)}>Cancel</Button><Button type="submit" isLoading={saveTask.isPending}>{editingTask ? "Save task" : "Create task"}</Button></div>
        </form>
      </Modal>

      <Modal open={applicationModalOpen} onClose={() => setApplicationModalOpen(false)} title="Apply to join">
        <form className="space-y-4" onSubmit={(event) => {
          event.preventDefault();
          apply.mutate(undefined, { onSuccess: () => setApplicationModalOpen(false) });
        }}>
          <label className="block space-y-1.5 text-sm text-white/70">
            Tell the team why you want to join
            <textarea rows={4} value={applicationMessage} onChange={(event) => setApplicationMessage(event.target.value)} className="w-full rounded-xl border border-white/10 bg-[#14151c] p-3 text-white" />
          </label>
          <div className="flex justify-end gap-2">
            <Button type="button" variant="ghost" onClick={() => setApplicationModalOpen(false)}>Cancel</Button>
            <Button type="submit" isLoading={apply.isPending}>Send application</Button>
          </div>
        </form>
      </Modal>

      <ConfirmDialog
        open={Boolean(confirmAction)}
        onClose={() => setConfirmAction(null)}
        title={
          confirmAction?.kind === "deleteProject"
            ? "Delete project?"
            : confirmAction?.kind === "removeMember"
              ? `Remove ${confirmAction.name}?`
              : confirmAction?.kind === "leaveTeam"
                ? "Leave this project?"
                : confirmAction?.kind === "deleteTask"
                  ? "Delete sprint task?"
                  : "Decline project invitation?"
        }
        description={
          confirmAction?.kind === "deleteProject"
            ? "This soft-deletes the project and cancels all pending invitations. Platform administrators can restore it from Archive if needed."
            : confirmAction?.kind === "removeMember"
              ? `Remove ${confirmAction.name} from the squad? Any sprint tasks assigned to them will be unassigned.`
              : confirmAction?.kind === "leaveTeam"
                ? "You will lose access to the sprint board and your assigned tasks will be cleared."
                : confirmAction?.kind === "deleteTask"
                  ? `Delete "${confirmAction.title}" from the sprint board?`
                  : "Declining releases your reserved seat back to the project creator."
        }
        confirmLabel={
          confirmAction?.kind === "deleteProject"
            ? "Delete project"
            : confirmAction?.kind === "removeMember"
              ? "Remove member"
              : confirmAction?.kind === "leaveTeam"
                ? "Leave team"
                : confirmAction?.kind === "deleteTask"
                  ? "Delete task"
                  : "Decline invitation"
        }
        variant="danger"
        isLoading={
          deleteProject.isPending ||
          removeMember.isPending ||
          deleteTask.isPending ||
          rejectInvitation.isPending
        }
        onConfirm={async () => {
          if (!confirmAction) return;
          if (confirmAction.kind === "deleteProject") {
            await deleteProject.mutateAsync();
          } else if (confirmAction.kind === "removeMember" || confirmAction.kind === "leaveTeam") {
            await removeMember.mutateAsync(confirmAction.studentId);
          } else if (confirmAction.kind === "deleteTask") {
            await deleteTask.mutateAsync(confirmAction.taskId);
          } else if (confirmAction.kind === "declineInvitation") {
            await rejectInvitation.mutateAsync(confirmAction.invitationId);
          }
          setConfirmAction(null);
        }}
      />
    </div>
  );
}

function ApplicationRow({
  application,
  canReview,
  isBusy,
  onStatus,
  onWithdraw,
}: {
  application: ProjectApplicationDto;
  canReview: boolean;
  isBusy: boolean;
  onStatus?: (status: Extract<ApplicationStatus, "Accepted" | "Rejected">) => void;
  onWithdraw: () => void;
}) {
  return (
    <article className="flex flex-wrap items-center justify-between gap-4 rounded-2xl border border-white/10 bg-[#1b1d26] p-4">
      <div>
        <h3 className="font-semibold text-white">
          <Link
            to={`/students/${application.studentId}`}
            className="transition-colors hover:text-[#d3fb52]"
          >
            {application.studentName}
          </Link>
        </h3>
        {application.message && <p className="mt-1 max-w-2xl text-sm text-white/55">{application.message}</p>}
        <p className="mt-1 text-xs text-white/40">{new Date(application.appliedAt).toLocaleDateString()} · {application.status}</p>
      </div>
      <div className="flex gap-2">
        {canReview && onStatus && application.status === APPLICATION_STATUSES.Pending && (
          <>
            <Button size="sm" isLoading={isBusy} onClick={() => onStatus(APPLICATION_STATUSES.Accepted)}>Accept</Button>
            <Button size="sm" variant="outline" disabled={isBusy} onClick={() => onStatus(APPLICATION_STATUSES.Rejected)}>Reject</Button>
          </>
        )}
        {!canReview && application.status === APPLICATION_STATUSES.Pending && (
          <Button size="sm" variant="outline" isLoading={isBusy} onClick={onWithdraw}>Withdraw</Button>
        )}
      </div>
    </article>
  );
}
