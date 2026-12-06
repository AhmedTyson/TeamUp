// Date: 2026-11-21
// Purpose: Organization service contract with actor-scoped multi-tenant authorization parameters (STRIDE THR-T-01, THR-E-01).

using TeamUp.Application.Common;
using TeamUp.Domain.Enums;

namespace TeamUp.Application.Organizations;

public interface IOrganizationService
{
    Task<PagedResult<OrganizationSummaryDto>> GetOrganizationsAsync(
        string? search,
        string? category,
        PageRequest page,
        OrganizationScope? scope = null,
        int? universityId = null,
        bool? recruitingOnly = null,
        CancellationToken ct = default);

    /// <summary>Distinct organization categories in use, most used first, so directory filters are data-driven.</summary>
    Task<IReadOnlyList<string>> GetOrganizationCategoriesAsync(CancellationToken ct = default);

    /// <summary>Loads summary cards for an explicit set of organization IDs without arbitrary page truncation.</summary>
    Task<IReadOnlyList<OrganizationSummaryDto>> GetOrganizationsByIdsAsync(IReadOnlyCollection<int> organizationIds, CancellationToken ct = default);

    /// <summary>Lightweight bounded lookup list for filter dropdowns without loading descriptions or counts.</summary>
    Task<IReadOnlyList<OrganizationLookupDto>> GetOrganizationLookupAsync(CancellationToken ct = default);

    Task<OrganizationDetailDto> GetOrganizationByIdAsync(int id, int viewerStudentId = 0, string? viewerRole = null, CancellationToken ct = default);
    Task<OrganizationDetailDto> GetPublicOrganizationByIdAsync(int id, CancellationToken ct = default);
    Task<OrganizationDetailDto> CreateOrganizationAsync(int creatorStudentId, CreateOrganizationRequest request, CancellationToken ct = default);
    Task<OrganizationDetailDto> UpdateOrganizationAsync(int id, int actorStudentId, string? actorRole, UpdateOrganizationRequest request, CancellationToken ct = default);
    Task DeleteOrganizationAsync(int id, CancellationToken ct = default);

    Task<IReadOnlyList<OrganizationMemberDto>> GetMembersAsync(int organizationId, int viewerStudentId = 0, string? viewerRole = null, CancellationToken ct = default);
    Task<OrganizationMemberDto> UpdateMemberRoleAsync(int organizationId, int studentId, int actorStudentId, string? actorRole, UpdateOrganizationMemberRequest request, CancellationToken ct = default);
    Task RemoveMemberAsync(int organizationId, int studentId, int actorStudentId, string? actorRole, CancellationToken ct = default);

    Task<IReadOnlyList<OrganizationUnitDto>> GetUnitsAsync(int organizationId, CancellationToken ct = default);
    Task<OrganizationUnitDto> CreateUnitAsync(int organizationId, int actorStudentId, string? actorRole, CreateOrganizationUnitRequest request, CancellationToken ct = default);
    Task<OrganizationUnitDto> UpdateUnitAsync(int organizationId, int unitId, int actorStudentId, string? actorRole, UpdateOrganizationUnitRequest request, CancellationToken ct = default);
    Task DeleteUnitAsync(int organizationId, int unitId, int actorStudentId, string? actorRole, CancellationToken ct = default);

    Task<OrganizationHierarchyDto> GetHierarchyAsync(
        int organizationId, bool includeEmails = true, int viewerStudentId = 0, string? viewerRole = null, CancellationToken ct = default);
    Task<IReadOnlyList<OrganizationParticipantDto>> GetParticipantsAsync(
        int organizationId, int actorStudentId = 0, string? actorRole = null, CancellationToken ct = default);

    Task<IReadOnlyList<MembershipApplicationDto>> GetMyApplicationsAsync(int studentId, CancellationToken ct = default);
    Task<IReadOnlyList<MembershipApplicationDto>> GetApplicationsAsync(int organizationId, int actorStudentId, string? actorRole, CancellationToken ct = default);
    Task<MembershipApplicationDto> ApplyForMembershipAsync(int organizationId, int studentId, CreateMembershipApplicationRequest request, CancellationToken ct = default);
    Task<MembershipApplicationDto> ReviewApplicationAsync(int organizationId, int applicationId, int actorStudentId, string? actorRole, ReviewMembershipApplicationRequest request, CancellationToken ct = default);
    Task<MembershipApplicationDto> UpdateApplicationStageAsync(int organizationId, int applicationId, int actorStudentId, string? actorRole, UpdateApplicationStageRequest request, CancellationToken ct = default);
    Task WithdrawApplicationAsync(int organizationId, int applicationId, int studentId, CancellationToken ct = default);
    Task<string> ExportApplicationsCsvAsync(int organizationId, int actorStudentId, string? actorRole, CancellationToken ct = default);

    Task<OrganizationCreationRequestDto> SubmitOrganizationCreationRequestAsync(int requesterStudentId, CreateOrganizationProposalRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<OrganizationCreationRequestDto>> GetMyOrganizationCreationRequestsAsync(int requesterStudentId, CancellationToken ct = default);
    Task WithdrawOrganizationCreationRequestAsync(int requestId, int requesterStudentId, CancellationToken ct = default);
    Task<PagedResult<OrganizationCreationRequestDto>> GetAdminOrganizationCreationRequestsAsync(ApplicationStatus? status, string? search, PageRequest page, CancellationToken ct = default);
    Task<OrganizationCreationRequestDto> ReviewOrganizationCreationRequestAsync(int requestId, int reviewerAdminId, ReviewOrganizationProposalRequest review, CancellationToken ct = default);
}
