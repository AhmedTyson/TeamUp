/**
 * @date 2026-11-21
 * @purpose Modular root client-side router composing all 4 zero-conflict developer route fragments with Suspense fallback.
 */
import { Suspense } from "react";
import { useRoutes, type RouteObject } from "react-router-dom";
import { AppShell } from "@/components/layout/AppShell";
import { PageSkeleton } from "@/components/ui/PageSkeleton";
import { NotFoundPage } from "@/pages/NotFoundPage";
import { authRoutes } from "./routes/authRoutes";
import { communityRoutes } from "./routes/communityRoutes";
import { orgEventRoutes } from "./routes/orgEventRoutes";
import { projectRoutes } from "./routes/projectRoutes";

const appRouteObjects: RouteObject[] = [
  {
    element: <AppShell />,
    children: [
      ...communityRoutes,
      ...authRoutes,
      ...projectRoutes,
      ...orgEventRoutes,
      { path: "*", element: <NotFoundPage /> },
    ],
  },
];

export function AppRouter() {
  const element = useRoutes(appRouteObjects);
  return <Suspense fallback={<PageSkeleton />}>{element}</Suspense>;
}
