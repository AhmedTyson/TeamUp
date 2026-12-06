// Date: 2026-12-06
// Purpose: Explicit query extensions encapsulating legitimate soft-delete bypasses (PDF-05) so every IgnoreQueryFilters call is self-documenting.

using Microsoft.EntityFrameworkCore;
using TeamUp.Domain.Common;

namespace TeamUp.Application.Common;

public static class QueryExtensions
{
    /// <summary>
    /// Explicitly disables only the <see cref="QueryFilterNames.SoftDelete"/> query filter (never future tenant filters).
    /// Intended strictly for PlatformAdmin recycle-bin inspection, restore flows, and uniqueness/membership re-activation checks.
    /// </summary>
    public static IQueryable<TEntity> IncludeSoftDeleted<TEntity>(this IQueryable<TEntity> query)
        where TEntity : class =>
        query.IgnoreQueryFilters([QueryFilterNames.SoftDelete]);
}
