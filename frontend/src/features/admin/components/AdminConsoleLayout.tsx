/**
 * @date 2026-12-06
 * @purpose Shared PlatformAdmin console header and scrollable sub-navigation with live pending badges and scroll-fade cues across all /admin/* routes.
 */
import { useQueryClient } from "@tanstack/react-query";
import {
  Award,
  Building2,
  ClipboardList,
  Inbox,
  LayoutDashboard,
  Mail,
  MailOpen,
  RotateCcw,
  Sparkles,
  UserCog,
} from "lucide-react";
import type { ReactNode } from "react";
import { NavLink } from "react-router-dom";
import type { AdminDashboardStats } from "@/api";
import { DashboardRoleSwitcher } from "@/features/dashboard/components/DashboardRoleSwitcher";
import { cn } from "@/lib/cn";
import { queryKeys } from "@/lib/queryKeys";

export interface AdminConsoleLayoutProps {
  title: string;
  description: string;
  actions?: ReactNode;
  children: ReactNode;
}

const ADMIN_TABS = [
  { to: "/admin", label: "Overview", icon: LayoutDashboard, end: true, badgeKey: null },
  {
    to: "/admin/organization-requests",
    label: "Org Requests",
    icon: Inbox,
    end: false,
    badgeKey: "orgRequests" as const,
  },
  {
    to: "/admin/invitations",
    label: "Invitations",
    icon: MailOpen,
    end: false,
    badgeKey: "invitations" as const,
  },
  { to: "/admin/catalog", label: "Academic Catalog", icon: Building2, end: false, badgeKey: null },
  { to: "/skills", label: "Skills", icon: Sparkles, end: false, badgeKey: null },
  { to: "/admin/roles", label: "Role Governance", icon: UserCog, end: false, badgeKey: null },
  {
    to: "/admin/gamification",
    label: "Badges & XP",
    icon: Award,
    end: false,
    badgeKey: null,
  },
  { to: "/admin/restore", label: "Archive", icon: RotateCcw, end: false, badgeKey: null },
  { to: "/admin/audit-logs", label: "Activity Log", icon: ClipboardList, end: false, badgeKey: null },
  { to: "/admin/communications", label: "Reports & Comms", icon: Mail, end: false, badgeKey: null },
] as const;

export function AdminConsoleLayout({
  title,
  description,
  actions,
  children,
}: AdminConsoleLayoutProps) {
  const queryClient = useQueryClient();
  const cachedStats = queryClient.getQueryData<AdminDashboardStats>(queryKeys.admin.dashboard);

  const badgeCountFor = (key: "orgRequests" | "invitations" | null): number => {
    if (!cachedStats || !key) return 0;
    if (key === "orgRequests") return cachedStats.pendingOrganizationRequestsCount ?? 0;
    return cachedStats.pendingProjectInvitationsCount ?? 0;
  };

  return (
    <div className="space-y-6">
      <DashboardRoleSwitcher />

      <div className="flex flex-col justify-between gap-4 sm:flex-row sm:items-end">
        <div className="min-w-0 space-y-1.5">
          <h1
            className="break-words text-2xl font-bold tracking-tight text-white sm:text-3xl md:text-4xl"
            style={{ fontFamily: "var(--font-heading)" }}
          >
            {title}
          </h1>
          <p className="max-w-2xl text-sm text-[#9ca3af]">{description}</p>
        </div>

        {actions && <div className="flex shrink-0 flex-wrap items-center gap-2.5">{actions}</div>}
      </div>

      {/* Sub-navigation: horizontally scrollable with fade on mobile, clean wrapped row on desktop so no tab clips */}
      <div className="relative border-b border-white/[0.085]">
        <div
          aria-hidden="true"
          className="pointer-events-none absolute inset-y-0 right-0 z-10 w-10 bg-gradient-to-l from-[#14151c] to-transparent lg:hidden"
        />
        <nav
          aria-label="Platform admin sections"
          className="no-scrollbar flex items-center gap-1.5 overflow-x-auto pb-3 pr-8 lg:flex-wrap lg:overflow-visible lg:pr-0"
        >
          {ADMIN_TABS.map((tab) => {
            const Icon = tab.icon;
            const badgeCount = badgeCountFor(tab.badgeKey);
            return (
              <NavLink
                key={tab.to}
                to={tab.to}
                end={tab.end}
                className={({ isActive }) =>
                  cn(
                    "inline-flex min-h-[40px] shrink-0 items-center gap-1.5 rounded-xl px-3 py-1.5 text-xs font-semibold transition-colors sm:min-h-[36px]",
                    "focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#d3fb52]",
                    isActive
                      ? "bg-[#d3fb52] text-[#14151c]"
                      : "border border-white/10 bg-[#1b1d26] text-white/75 hover:border-[#d3fb52]/35 hover:text-white",
                  )
                }
              >
                {({ isActive }) => (
                  <>
                    <Icon className="size-4 shrink-0" aria-hidden="true" />
                    <span>{tab.label}</span>
                    {badgeCount > 0 && (
                      <span
                        className={cn(
                          "inline-flex min-w-5 items-center justify-center rounded-full px-1.5 py-0.5 font-mono text-[10px] font-bold tabular-nums",
                          isActive
                            ? "bg-[#14151c]/15 text-[#14151c]"
                            : "bg-amber-400/20 text-amber-200",
                        )}
                      >
                        {badgeCount > 99 ? "99+" : badgeCount}
                      </span>
                    )}
                  </>
                )}
              </NavLink>
            );
          })}
        </nav>
      </div>

      <div className="space-y-6">{children}</div>
    </div>
  );
}
