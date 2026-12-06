# ADR 001: Direct Application Services Over MediatR

- **Date:** 2026-12-06
- **Status:** Accepted

## Context
Many .NET templates introduce MediatR request/handler indirection for every endpoint. TeamUp serves ~90 focused REST endpoints across 5 bounded modules maintained by a small student/full-stack team.

## Decision
Use explicit, constructor-injected feature service interfaces (`IProjectService`, `IOrganizationService`, `IEventService`, `IAdminService`, `IProjectInvitationService`, etc.) paired with a minimal in-process `IDomainEventDispatcher` for deferred post-commit side effects.

## Consequences
- Go-to-definition lands directly on the executing method with zero reflection or pipeline magic.
- Lower per-request allocations and faster cold starts on MonsterASP.NET's 256 MB IIS worker pool.
- Cross-cutting concerns (validation, verified-email write gating, correlation IDs, exception translation) live in explicit ASP.NET Core filters and middleware.
