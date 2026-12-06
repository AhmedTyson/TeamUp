// Date: 2026-12-06
// Purpose: Pure keyset (cursor-based) pagination contracts and URL-safe Base64 v1 cursor codec eliminating SQL OFFSET scans on large feeds and directories.

using System.Buffers.Text;
using System.Globalization;
using System.Text;
using TeamUp.Application.Common.Exceptions;

namespace TeamUp.Application.Common;

public sealed record CursorPagedResult<T>(
    IReadOnlyList<T> Items,
    int PageSize,
    string? NextCursor,
    string? PreviousCursor,
    bool HasNextPage,
    bool HasPreviousPage,
    int? TotalCount = null);

public sealed record CursorPageRequest(
    string? Cursor = null,
    int PageSize = 20,
    string? Direction = null)
{
    public const int MaxPageSize = 100;
    public int SafePageSize => Math.Clamp(PageSize, 1, MaxPageSize);
    public bool HasCursor => !string.IsNullOrWhiteSpace(Cursor);
    public bool IsBackward => string.Equals(Direction?.Trim(), "prev", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Direction?.Trim(), "previous", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Stateless URL-safe Base64 v1 keyset cursor encoder/decoder supporting deterministic composite tiebreakers.
/// Rejects malformed, oversized, or tampered cursors with <see cref="BadRequestException"/> (HTTP 400).
/// </summary>
public static class KeysetCursorCodec
{
    private const string Version = "v1";
    private const int MaxCursorLength = 512;

    public static string EncodeDateId(DateTime utcTimestamp, int id)
    {
        var ticks = DateTime.SpecifyKind(utcTimestamp, DateTimeKind.Utc).Ticks;
        return ToBase64Url($"{Version}|d|{ticks.ToString(CultureInfo.InvariantCulture)}|{id.ToString(CultureInfo.InvariantCulture)}");
    }

    public static (DateTime TimestampUtc, int Id) DecodeDateId(string cursor)
    {
        var parts = SplitParts(cursor, "d", 4);
        if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)
            || ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks
            || !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            || id < 0)
        {
            throw new BadRequestException("Invalid pagination cursor.");
        }

        return (new DateTime(ticks, DateTimeKind.Utc), id);
    }

    public static string EncodeLongId(long score, int id) =>
        ToBase64Url($"{Version}|l|{score.ToString(CultureInfo.InvariantCulture)}|{id.ToString(CultureInfo.InvariantCulture)}");

    public static (long Value, int Id) DecodeLongId(string cursor)
    {
        var parts = SplitParts(cursor, "l", 4);
        if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var val)
            || !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            || id < 0)
        {
            throw new BadRequestException("Invalid pagination cursor.");
        }

        return (val, id);
    }

    public static string EncodeTextId(string sortText, int id)
    {
        var safeText = Convert.ToBase64String(Encoding.UTF8.GetBytes(sortText ?? string.Empty));
        return ToBase64Url($"{Version}|s|{safeText}|{id.ToString(CultureInfo.InvariantCulture)}");
    }

    public static (string Text, int Id) DecodeTextId(string cursor)
    {
        var parts = SplitParts(cursor, "s", 4);
        if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id < 0)
            throw new BadRequestException("Invalid pagination cursor.");

        try
        {
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(parts[2]));
            return (text, id);
        }
        catch (FormatException)
        {
            throw new BadRequestException("Invalid pagination cursor.");
        }
    }

    public static string EncodeNameId(string firstName, string lastName, int id)
    {
        var f = Convert.ToBase64String(Encoding.UTF8.GetBytes(firstName ?? string.Empty));
        var l = Convert.ToBase64String(Encoding.UTF8.GetBytes(lastName ?? string.Empty));
        return ToBase64Url($"{Version}|n|{f}|{l}|{id.ToString(CultureInfo.InvariantCulture)}");
    }

    public static (string FirstName, string LastName, int Id) DecodeNameId(string cursor)
    {
        var parts = SplitParts(cursor, "n", 5);
        if (!int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id < 0)
            throw new BadRequestException("Invalid pagination cursor.");

        try
        {
            return (
                Encoding.UTF8.GetString(Convert.FromBase64String(parts[2])),
                Encoding.UTF8.GetString(Convert.FromBase64String(parts[3])),
                id);
        }
        catch (FormatException)
        {
            throw new BadRequestException("Invalid pagination cursor.");
        }
    }

    public static string EncodeIntId(int id) =>
        ToBase64Url($"{Version}|i|{id.ToString(CultureInfo.InvariantCulture)}");

    public static int DecodeIntId(string cursor)
    {
        var parts = SplitParts(cursor, "i", 3);
        if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id < 0)
            throw new BadRequestException("Invalid pagination cursor.");
        return id;
    }

    public static string EncodeFlagTextId(bool flag, string sortText, int id)
    {
        var safeText = Convert.ToBase64String(Encoding.UTF8.GetBytes(sortText ?? string.Empty));
        return ToBase64Url($"{Version}|bt|{(flag ? "1" : "0")}|{safeText}|{id.ToString(CultureInfo.InvariantCulture)}");
    }

    public static (bool Flag, string Text, int Id) DecodeFlagTextId(string cursor)
    {
        var parts = SplitParts(cursor, "bt", 5);
        if (parts[2] is not ("0" or "1")
            || !int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            || id < 0)
        {
            throw new BadRequestException("Invalid pagination cursor.");
        }

        try
        {
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(parts[3]));
            return (parts[2] == "1", text, id);
        }
        catch (FormatException)
        {
            throw new BadRequestException("Invalid pagination cursor.");
        }
    }

    public static string EncodeRankDateId(int rank, DateTime utcTimestamp, int id)
    {
        var ticks = DateTime.SpecifyKind(utcTimestamp, DateTimeKind.Utc).Ticks;
        return ToBase64Url($"{Version}|rd|{rank.ToString(CultureInfo.InvariantCulture)}|{ticks.ToString(CultureInfo.InvariantCulture)}|{id.ToString(CultureInfo.InvariantCulture)}");
    }

    public static (int Rank, DateTime TimestampUtc, int Id) DecodeRankDateId(string cursor)
    {
        var parts = SplitParts(cursor, "rd", 5);
        if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rank)
            || rank is < 0 or > 1
            || !long.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)
            || ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks
            || !int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            || id < 0)
        {
            throw new BadRequestException("Invalid pagination cursor.");
        }

        return (rank, new DateTime(ticks, DateTimeKind.Utc), id);
    }

    /// <summary>
    /// Finalizes a <c>Take(pageSize + 1)</c> keyset page (handling backward inversion cleanly) into cursor pointers.
    /// </summary>
    public static (List<T> PageItems, string? NextCursor, string? PreviousCursor, bool HasNext, bool HasPrev) FinalizeSlice<T>(
        List<T> rawRows,
        int pageSize,
        bool hadCursor,
        bool isBackward,
        Func<T, string> cursorFactory)
    {
        var hasMoreInQueryDir = rawRows.Count > pageSize;
        if (hasMoreInQueryDir)
        {
            rawRows.RemoveAt(rawRows.Count - 1);
        }

        if (isBackward)
        {
            rawRows.Reverse();
        }

        var hasNext = isBackward ? hadCursor : hasMoreInQueryDir;
        var hasPrev = isBackward ? hasMoreInQueryDir : hadCursor;

        if (rawRows.Count == 0)
        {
            return (rawRows, null, null, false, isBackward ? false : hadCursor);
        }

        var nextCursor = hasNext ? cursorFactory(rawRows[^1]) : null;
        var prevCursor = hasPrev ? cursorFactory(rawRows[0]) : null;
        return (rawRows, nextCursor, prevCursor, hasNext, hasPrev);
    }

    private static string[] SplitParts(string cursor, string expectedKind, int expectedCount)
    {
        if (string.IsNullOrWhiteSpace(cursor) || cursor.Length > MaxCursorLength)
            throw new BadRequestException("Invalid pagination cursor.");

        string decoded;
        try
        {
            var bytes = Base64Url.DecodeFromChars(cursor.Trim());
            decoded = Encoding.UTF8.GetString(bytes);
        }
        catch (FormatException)
        {
            throw new BadRequestException("Invalid pagination cursor.");
        }

        var parts = decoded.Split('|');
        if (parts.Length != expectedCount || parts[0] != Version || parts[1] != expectedKind)
            throw new BadRequestException("Invalid pagination cursor.");

        return parts;
    }

    private static string ToBase64Url(string raw) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(raw));
}
