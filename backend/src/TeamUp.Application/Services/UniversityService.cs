// Date: 2026-11-21
// Purpose: University catalog service with IMemoryCache read-through caching, automatic invalidation, and audited soft-delete.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using TeamUp.Application.Common;
using TeamUp.Application.Common.Caching;
using TeamUp.Application.Common.Exceptions;
using TeamUp.Application.Common.Interfaces;
using TeamUp.Application.Common.Security;
using TeamUp.Application.Universities;
using TeamUp.Domain.Entities;

namespace TeamUp.Application.Services;

public sealed class UniversityService(
    IAppDbContext db,
    HybridCache cache,
    IAuditLogService auditLog) : IUniversityService
{
    #region Queries

    public async Task<PagedResult<UniversityDto>> GetUniversitiesAsync(string? search, PageRequest page, CancellationToken ct = default)
    {
        var query = db.Universities.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(u => u.Name.Contains(term) || u.City.Contains(term) || u.Country.Contains(term));
        }

        var pageSize = page.SafePageSize;
        var total = await query.CountAsync(ct);
        var useKeyset = page.HasCursor || page.SafePage == 1;
        var isBackward = page.HasCursor && page.IsBackward;

        if (page.HasCursor)
        {
            var (name, id) = KeysetCursorCodec.DecodeTextId(page.Cursor!);
#pragma warning disable CA1309 // EF Core translates 2-arg string.Compare to SQL relational < / > on SQL Server and SQLite.
            query = isBackward
                ? query.Where(u => string.Compare(u.Name, name) < 0 || (u.Name == name && u.UniversityId < id))
                : query.Where(u => string.Compare(u.Name, name) > 0 || (u.Name == name && u.UniversityId > id));
#pragma warning restore CA1309
        }

        var ordered = isBackward
            ? query.OrderByDescending(u => u.Name).ThenByDescending(u => u.UniversityId)
            : query.OrderBy(u => u.Name).ThenBy(u => u.UniversityId);

        var items = await (useKeyset ? ordered.Take(pageSize + 1) : ordered.Skip(page.Skip).Take(pageSize))
            .Select(u => new UniversityDto(
                u.UniversityId,
                u.Name,
                u.City,
                u.Country,
                u.Website,
                u.LogoUrl,
                u.Faculties.Count))
            .ToListAsync(ct);

        if (useKeyset)
        {
            var (slice, next, prev, hasNext, hasPrev) = KeysetCursorCodec.FinalizeSlice(
                items, pageSize, page.HasCursor, isBackward, x => KeysetCursorCodec.EncodeTextId(x.Name, x.UniversityId));
            return new PagedResult<UniversityDto>(slice, page.SafePage, pageSize, total, next, prev, hasNext, hasPrev);
        }

        var hasNextLegacy = page.Skip + items.Count < total;
        var hasPrevLegacy = page.SafePage > 1 && items.Count > 0;
        return new PagedResult<UniversityDto>(
            items, page.SafePage, pageSize, total,
            hasNextLegacy && items.Count > 0 ? KeysetCursorCodec.EncodeTextId(items[^1].Name, items[^1].UniversityId) : null,
            hasPrevLegacy ? KeysetCursorCodec.EncodeTextId(items[0].Name, items[0].UniversityId) : null,
            hasNextLegacy, hasPrevLegacy);
    }

    public Task<IReadOnlyList<UniversityDetailDto>> GetAcademicCatalogAsync(CancellationToken ct = default) =>
        cache.GetOrCreateAsync(
            CatalogCacheKeys.AcademicCatalog,
            async token => (IReadOnlyList<UniversityDetailDto>)await db.Universities
                .AsNoTracking()
                .OrderBy(u => u.Name)
                .Select(u => new UniversityDetailDto(
                    u.UniversityId,
                    u.Name,
                    u.City,
                    u.Country,
                    u.Website,
                    u.LogoUrl,
                    u.Faculties
                        .OrderBy(f => f.Name)
                        .Select(f => new FacultySummaryDto(f.FacultyId, f.Name, f.Code))
                        .ToList()))
                .ToListAsync(token),
            options: CatalogCacheKeys.CatalogEntryOptions,
            tags: [CatalogCacheKeys.Tags.AcademicCatalog],
            cancellationToken: ct).AsTask();

    public async Task<UniversityDetailDto> GetUniversityByIdAsync(int id, CancellationToken ct = default)
    {
        var uni = await db.Universities
            .AsNoTracking()
            .Include(u => u.Faculties)
            .FirstOrDefaultAsync(u => u.UniversityId == id, ct)
            ?? throw new NotFoundException($"University with ID {id} was not found.");

        var faculties = uni.Faculties
            .OrderBy(f => f.Name)
            .Select(f => new FacultySummaryDto(f.FacultyId, f.Name, f.Code))
            .ToList();

        return new UniversityDetailDto(uni.UniversityId, uni.Name, uni.City, uni.Country, uni.Website, uni.LogoUrl, faculties);
    }

    #endregion

    #region Mutations

    public async Task<UniversityDetailDto> CreateUniversityAsync(CreateUniversityRequest req, CancellationToken ct = default)
    {
        var name = req.Name.Trim();

        if (await db.Universities.AnyAsync(u => u.Name == name, ct))
            throw new ConflictException($"A university named '{name}' already exists.");

        var uni = new University
        {
            Name = name,
            City = req.City.Trim(),
            Country = req.Country.Trim(),
            Website = string.IsNullOrWhiteSpace(req.Website) ? null : req.Website.Trim(),
            LogoUrl = string.IsNullOrWhiteSpace(req.LogoUrl) ? null : req.LogoUrl.Trim(),
        };

        db.Universities.Add(uni);
        await db.SaveChangesAsync(ct);
        await cache.RemoveAsync(CatalogCacheKeys.AcademicCatalog, ct);

        return new UniversityDetailDto(uni.UniversityId, uni.Name, uni.City, uni.Country, uni.Website, uni.LogoUrl, []);
    }

    public async Task<UniversityDetailDto> UpdateUniversityAsync(int id, UpdateUniversityRequest req, CancellationToken ct = default)
    {
        var uni = await db.Universities
            .Include(u => u.Faculties)
            .FirstOrDefaultAsync(u => u.UniversityId == id, ct)
            ?? throw new NotFoundException($"University with ID {id} was not found.");

        var name = req.Name.Trim();
        if (!string.Equals(uni.Name, name, StringComparison.OrdinalIgnoreCase))
        {
            if (await db.Universities.AnyAsync(u => u.UniversityId != id && u.Name == name, ct))
                throw new ConflictException($"A university named '{name}' already exists.");
        }

        uni.Name = name;
        uni.City = req.City.Trim();
        uni.Country = req.Country.Trim();
        uni.Website = string.IsNullOrWhiteSpace(req.Website) ? null : req.Website.Trim();
        uni.LogoUrl = string.IsNullOrWhiteSpace(req.LogoUrl) ? null : req.LogoUrl.Trim();

        await db.SaveChangesAsync(ct);
        await cache.RemoveAsync(CatalogCacheKeys.AcademicCatalog, ct);

        var faculties = uni.Faculties
            .OrderBy(f => f.Name)
            .Select(f => new FacultySummaryDto(f.FacultyId, f.Name, f.Code))
            .ToList();

        return new UniversityDetailDto(uni.UniversityId, uni.Name, uni.City, uni.Country, uni.Website, uni.LogoUrl, faculties);
    }

    public async Task DeleteUniversityAsync(int id, CancellationToken ct = default)
    {
        var uni = await db.Universities
            .Include(u => u.Faculties)
            .FirstOrDefaultAsync(u => u.UniversityId == id, ct)
            ?? throw new NotFoundException($"University with ID {id} was not found.");

        var uniName = uni.Name;

        // Cascade soft-delete to faculties
        foreach (var faculty in uni.Faculties)
        {
            db.Faculties.Remove(faculty);
        }

        db.Universities.Remove(uni);
        await db.SaveChangesAsync(ct);
        await cache.RemoveAsync(CatalogCacheKeys.AcademicCatalog, ct);

        await auditLog.RecordAsync(
            "EntitySoftDeleted",
            "University",
            id.ToString(),
            oldValues: new { id, Name = uniName },
            newValues: new { DeletedAt = uni.DeletedAt },
            ct: ct);
    }

    #endregion
}
