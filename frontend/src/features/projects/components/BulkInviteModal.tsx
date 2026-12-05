/**
 * @date 2026-12-06
 * @purpose Modal for sending atomic bulk project invitations with live seat-reservation capacity indicator and per-conflict feedback.
 */
import { zodResolver } from "@hookform/resolvers/zod";
import { AlertCircle, Send, Users, X } from "lucide-react";
import { useEffect, useState } from "react";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { Avatar, Button, Modal, Select } from "@/components/ui";
import { useBulkSendInvitationsMutation } from "../hooks/useInvitationHooks";

const bulkInviteSchema = z.object({
  proposedRole: z
    .string()
    .trim()
    .min(1, "Proposed role is required.")
    .max(60, "Proposed role must be 60 characters or fewer."),
  message: z.string().max(500, "Message must be 500 characters or fewer.").optional(),
  expiresInDays: z.number().int().min(1).max(90),
});

type BulkInviteFormValues = z.infer<typeof bulkInviteSchema>;

export interface BulkInviteCandidate {
  studentId: number;
  fullName: string;
  photoUrl?: string | null;
  matchPercentage?: number;
}

export interface BulkInviteModalProps {
  open: boolean;
  onClose: () => void;
  projectId: number;
  projectTitle?: string;
  teamSize: number;
  maxTeamSize: number;
  pendingInvitationCount: number;
  candidates: BulkInviteCandidate[];
  onRemoveCandidate: (studentId: number) => void;
  onSuccess?: () => void;
}

export function BulkInviteModal({
  open,
  onClose,
  projectId,
  projectTitle,
  teamSize,
  maxTeamSize,
  pendingInvitationCount,
  candidates,
  onRemoveCandidate,
  onSuccess,
}: BulkInviteModalProps) {
  const [serverError, setServerError] = useState<string | null>(null);
  const bulkMutation = useBulkSendInvitationsMutation(projectId);

  const form = useForm<BulkInviteFormValues>({
    resolver: zodResolver(bulkInviteSchema),
    mode: "onTouched",
    defaultValues: {
      proposedRole: "Member",
      message: "",
      expiresInDays: 14,
    },
  });

  useEffect(() => {
    if (open) {
      setServerError(null);
      form.reset({ proposedRole: "Member", message: "", expiresInDays: 14 });
    }
  }, [open, form]);

  const openSeats = Math.max(0, maxTeamSize - teamSize - pendingInvitationCount);
  const exceedsSeats = candidates.length > openSeats;
  const watchedMessage = form.watch("message") ?? "";

  const memberPct = maxTeamSize > 0 ? Math.min(100, (teamSize / maxTeamSize) * 100) : 0;
  const reservedPct =
    maxTeamSize > 0
      ? Math.min(100 - memberPct, (pendingInvitationCount / maxTeamSize) * 100)
      : 0;
  const batchPct =
    maxTeamSize > 0
      ? Math.min(100 - memberPct - reservedPct, (candidates.length / maxTeamSize) * 100)
      : 0;

  const handleSubmit = form.handleSubmit(async (values) => {
    if (candidates.length === 0 || exceedsSeats) return;
    setServerError(null);
    try {
      await bulkMutation.mutateAsync({
        studentIds: candidates.map((c) => c.studentId),
        proposedRole: values.proposedRole.trim(),
        message: values.message?.trim() ? values.message.trim() : null,
        expiresInDays: values.expiresInDays,
      });
      onSuccess?.();
      onClose();
    } catch (err: unknown) {
      setServerError(err instanceof Error ? err.message : "Could not send bulk invitations.");
    }
  });

  return (
    <Modal
      open={open}
      onClose={onClose}
      title={`Bulk invite ${candidates.length} ${candidates.length === 1 ? "candidate" : "candidates"}`}
      description={
        projectTitle
          ? `All invitations for "${projectTitle}" are sent atomically and reserve seats immediately.`
          : "All selected invitations are validated and sent together in one atomic batch."
      }
      size="lg"
      preventClose={bulkMutation.isPending}
      isDirty={form.formState.isDirty}
      footer={
        <>
          <Button
            type="button"
            variant="ghost"
            onClick={onClose}
            disabled={bulkMutation.isPending}
          >
            Cancel
          </Button>
          <Button
            type="submit"
            form="bulk-invite-form"
            variant="primary"
            isLoading={bulkMutation.isPending}
            disabled={candidates.length === 0 || exceedsSeats}
            leftIcon={<Send className="size-3.5" aria-hidden="true" />}
          >
            Send {candidates.length} {candidates.length === 1 ? "invitation" : "invitations"}
          </Button>
        </>
      }
    >
      <form id="bulk-invite-form" onSubmit={handleSubmit} className="space-y-4">
        {/* Live Seat Reservation Bar */}
        <div className="space-y-2 rounded-2xl border border-white/10 bg-[#14151c] p-4">
          <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
            <span className="inline-flex items-center gap-1.5 font-semibold text-white">
              <Users className="size-3.5 text-[#d3fb52]" aria-hidden="true" />
              Seat reservation forecast
            </span>
            <span
              className={`font-mono font-semibold tabular-nums ${
                exceedsSeats ? "text-red-300" : "text-[#d3fb52]"
              }`}
            >
              {teamSize + pendingInvitationCount + candidates.length} / {maxTeamSize} seats
            </span>
          </div>
          <div className="flex h-2.5 overflow-hidden rounded-full bg-white/10">
            <div
              className="bg-emerald-400 transition-all"
              style={{ width: `${memberPct}%` }}
              title={`${teamSize} active members`}
            />
            <div
              className="bg-amber-400 transition-all"
              style={{ width: `${reservedPct}%` }}
              title={`${pendingInvitationCount} existing pending invitations`}
            />
            <div
              className={`transition-all ${exceedsSeats ? "bg-red-400" : "bg-[#d3fb52]"}`}
              style={{ width: `${batchPct}%` }}
              title={`${candidates.length} selected for this batch`}
            />
          </div>
          <div className="flex flex-wrap items-center gap-x-4 gap-y-1 text-[11px] text-white/60">
            <span className="inline-flex items-center gap-1.5">
              <span className="size-2 rounded-full bg-emerald-400" aria-hidden="true" />
              {teamSize} members
            </span>
            <span className="inline-flex items-center gap-1.5">
              <span className="size-2 rounded-full bg-amber-400" aria-hidden="true" />
              {pendingInvitationCount} reserved
            </span>
            <span className="inline-flex items-center gap-1.5">
              <span
                className={`size-2 rounded-full ${exceedsSeats ? "bg-red-400" : "bg-[#d3fb52]"}`}
                aria-hidden="true"
              />
              {candidates.length} new ({openSeats} open)
            </span>
          </div>
        </div>

        {exceedsSeats && (
          <div
            role="alert"
            className="flex items-start gap-2.5 rounded-xl border border-amber-400/35 bg-amber-500/12 p-3 text-xs text-amber-200"
          >
            <AlertCircle className="mt-0.5 size-4 shrink-0 text-amber-400" aria-hidden="true" />
            <span>
              Remove {candidates.length - openSeats}{" "}
              {candidates.length - openSeats === 1 ? "candidate" : "candidates"} or increase maximum
              team size — only {openSeats} unreserved {openSeats === 1 ? "seat is" : "seats are"}{" "}
              available.
            </span>
          </div>
        )}

        {serverError && (
          <div
            role="alert"
            className="flex items-start gap-2.5 rounded-xl border border-red-500/35 bg-red-500/12 p-3 text-xs text-red-200"
          >
            <AlertCircle className="mt-0.5 size-4 shrink-0 text-red-400" aria-hidden="true" />
            <span className="whitespace-pre-wrap">{serverError}</span>
          </div>
        )}

        {/* Selected Recipients */}
        <div className="space-y-1.5">
          <p className="text-[13px] font-medium text-white/85">Selected recipients</p>
          {candidates.length === 0 ? (
            <p className="rounded-xl border border-dashed border-white/15 p-3 text-center text-xs text-white/50">
              No candidates selected.
            </p>
          ) : (
            <div className="flex flex-wrap gap-2">
              {candidates.map((candidate) => (
                <span
                  key={candidate.studentId}
                  className="inline-flex items-center gap-2 rounded-full border border-white/12 bg-[#14151c] py-1 pl-1.5 pr-2 text-xs text-white"
                >
                  <Avatar
                    src={candidate.photoUrl ?? undefined}
                    name={candidate.fullName}
                    size="xs"
                  />
                  <span className="font-medium">{candidate.fullName}</span>
                  {candidate.matchPercentage !== undefined && (
                    <span className="font-mono text-[10px] text-[#d3fb52]">
                      {candidate.matchPercentage}%
                    </span>
                  )}
                  <button
                    type="button"
                    aria-label={`Remove ${candidate.fullName} from batch`}
                    onClick={() => onRemoveCandidate(candidate.studentId)}
                    className="inline-flex size-5 cursor-pointer items-center justify-center rounded-full text-white/55 hover:bg-white/10 hover:text-white"
                  >
                    <X className="size-3" aria-hidden="true" />
                  </button>
                </span>
              ))}
            </div>
          )}
        </div>

        <div className="grid gap-3 sm:grid-cols-3">
          <div className="space-y-1.5 sm:col-span-2">
            <label
              htmlFor="bulk-proposed-role"
              className="block text-[13px] font-medium text-white/85"
            >
              Shared proposed role
            </label>
            <input
              id="bulk-proposed-role"
              type="text"
              maxLength={60}
              {...form.register("proposedRole")}
              placeholder="e.g. Member, Core Builder"
              className="h-10 w-full rounded-xl border border-white/12 bg-[#14151c] px-3 text-sm text-white placeholder:text-white/35 focus:border-[#d3fb52]/60 focus:outline-none focus:ring-2 focus:ring-[#d3fb52]/30"
            />
            {form.formState.errors.proposedRole && (
              <p className="text-xs text-red-300">{form.formState.errors.proposedRole.message}</p>
            )}
          </div>

          <Select
            label="Expires in"
            value={String(form.watch("expiresInDays"))}
            options={[
              { value: "7", label: "7 days" },
              { value: "14", label: "14 days (default)" },
              { value: "30", label: "30 days" },
              { value: "60", label: "60 days" },
            ]}
            onChange={(e) =>
              form.setValue("expiresInDays", Number(e.target.value) || 14, { shouldDirty: true })
            }
          />
        </div>

        <div className="space-y-1.5">
          <div className="flex items-center justify-between text-[13px]">
            <label htmlFor="bulk-message" className="font-medium text-white/85">
              Shared message <span className="font-normal text-white/45">(optional)</span>
            </label>
            <span className="font-mono text-[11px] tabular-nums text-white/45">
              {watchedMessage.length}/500
            </span>
          </div>
          <textarea
            id="bulk-message"
            rows={3}
            maxLength={500}
            {...form.register("message")}
            placeholder="Introduce the project mission and invite them to join the squad…"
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
