// Date: 2026-12-06
// Purpose: Overflow-safe PageRequest and dual-capable PagedResult<T> carrying opaque keyset cursor metadata alongside page summaries.

namespace TeamUp.Application.Common;

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    string? NextCursor = null,
    string? PreviousCursor = null,
    bool HasNextPage = false,
    bool HasPreviousPage = false)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public sealed record PageRequest(
    int Page = 1,
    int PageSize = 20,
    string? Cursor = null,
    string? Direction = null)
{
    public const int MaxPageSize = 100;
    public int SafePage => Math.Max(1, Page);
    public int SafePageSize => Math.Clamp(PageSize, 1, MaxPageSize);

    /// <summary>Overflow-safe offset retained only for legacy page-number callers; prefer Cursor keyset navigation.</summary>
    public int Skip => (int)Math.Min((long)(SafePage - 1) * SafePageSize, int.MaxValue);

    public bool HasCursor => !string.IsNullOrWhiteSpace(Cursor);
    public bool IsBackward => string.Equals(Direction?.Trim(), "prev", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Direction?.Trim(), "previous", StringComparison.OrdinalIgnoreCase);
}
