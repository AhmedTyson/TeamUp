// Date: 2026-11-21
// Purpose: Append-only gamification scoring ledger service with level math, ranked leaderboard, and manual-adjustment audit logging.

using Microsoft.EntityFrameworkCore;
using TeamUp.Application.Common;
using TeamUp.Application.Common.Exceptions;
using TeamUp.Application.Common.Interfaces;
using TeamUp.Application.Common.Security;
using TeamUp.Application.Gamification;
using TeamUp.Domain.Entities;
using TeamUp.Domain.Enums;

namespace TeamUp.Application.Services;

public sealed class GamificationService(
    IAppDbContext db,
    IAuditLogService? auditLog = null,
    Microsoft.Extensions.Options.IOptions<GamificationOptions>? gamificationOptions = null,
    TimeProvider? timeProvider = null) : IGamificationService
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    #region Level Calculation & Score Ledger

    public StudentScoreDto CalculateLevelMetrics(int studentId, int totalPoints)
    {
        // LevelStepPoints is configurable; a non-positive configured value falls back to the default curve.
        var step = gamificationOptions?.Value.LevelStepPoints > 0
            ? gamificationOptions.Value.LevelStepPoints
            : new GamificationOptions().LevelStepPoints;
        var effectivePoints = Math.Max(totalPoints, 0);
        var level = (int)Math.Floor(Math.Sqrt(effectivePoints / (double)step)) + 1;
        var currentLevelStart = (int)Math.Pow(level - 1, 2) * step;
        var nextLevelThreshold = (int)Math.Pow(level, 2) * step;
        var pointsToNext = Math.Max(nextLevelThreshold - totalPoints, 0);

        double progress = 0.0;
        var span = nextLevelThreshold - currentLevelStart;
        if (span > 0)
        {
            var rawProgress = ((double)(effectivePoints - currentLevelStart) / span) * 100.0;
            progress = Math.Max(0.0, Math.Min(100.0, rawProgress));
        }

        return new StudentScoreDto(
            studentId,
            totalPoints,
            level,
            currentLevelStart,
            nextLevelThreshold,
            pointsToNext,
            Math.Round(progress, 2));
    }

    public async Task<StudentScoreDto> GetStudentScoreAsync(int studentId, CancellationToken ct = default)
    {
        var studentRow = await db.Students.AsNoTracking()
            .Where(s => s.StudentId == studentId)
            .Select(s => new { s.TotalPoints })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException($"Student with ID {studentId} was not found.");

        var clamped = (int)Math.Clamp(studentRow.TotalPoints, int.MinValue, int.MaxValue);
        return CalculateLevelMetrics(studentId, clamped);
    }

    public async Task<PagedResult<ScoreTransactionDto>> GetScoreTransactionsAsync(int studentId, PageRequest page, CancellationToken ct = default)
    {
        var studentExists = await db.Students.AsNoTracking().AnyAsync(s => s.StudentId == studentId, ct);
        if (!studentExists)
            throw new NotFoundException($"Student with ID {studentId} was not found.");

        var query = db.ScoreTransactions.AsNoTracking().Where(t => t.StudentId == studentId);
        var pageSize = page.SafePageSize;
        var total = await query.CountAsync(ct);

        if (page.HasCursor || page.SafePage == 1)
        {
            var isBackward = page.HasCursor && page.IsBackward;
            if (page.HasCursor)
            {
                var (ts, id) = KeysetCursorCodec.DecodeDateId(page.Cursor!);
                query = isBackward
                    ? query.Where(t => t.CreatedAt > ts || (t.CreatedAt == ts && t.TransactionId > id))
                    : query.Where(t => t.CreatedAt < ts || (t.CreatedAt == ts && t.TransactionId < id));
            }

            var ordered = isBackward
                ? query.OrderBy(t => t.CreatedAt).ThenBy(t => t.TransactionId)
                : query.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.TransactionId);

            var raw = await ordered.Take(pageSize + 1)
                .Select(t => new ScoreTransactionDto(
                    t.TransactionId,
                    t.StudentId,
                    t.Points,
                    t.Reason,
                    t.SourceType,
                    t.CreatedAt))
                .ToListAsync(ct);

            var (slice, next, prev, hasNext, hasPrev) = KeysetCursorCodec.FinalizeSlice(
                raw, pageSize, page.HasCursor, isBackward, x => KeysetCursorCodec.EncodeDateId(x.CreatedAt, x.TransactionId));
            return new PagedResult<ScoreTransactionDto>(slice, page.SafePage, pageSize, total, next, prev, hasNext, hasPrev);
        }

        var items = await query
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.TransactionId)
            .Skip(page.Skip).Take(pageSize)
            .Select(t => new ScoreTransactionDto(
                t.TransactionId,
                t.StudentId,
                t.Points,
                t.Reason,
                t.SourceType,
                t.CreatedAt))
            .ToListAsync(ct);

        var hasNextLegacy = page.Skip + items.Count < total;
        var hasPrevLegacy = page.SafePage > 1 && items.Count > 0;
        return new PagedResult<ScoreTransactionDto>(
            items, page.SafePage, pageSize, total,
            hasNextLegacy && items.Count > 0 ? KeysetCursorCodec.EncodeDateId(items[^1].CreatedAt, items[^1].TransactionId) : null,
            hasPrevLegacy ? KeysetCursorCodec.EncodeDateId(items[0].CreatedAt, items[0].TransactionId) : null,
            hasNextLegacy, hasPrevLegacy);
    }

    public async Task<ScoreTransactionDto> AddScoreTransactionAsync(
        int studentId, int points, string reason, ScoreSourceType sourceType = ScoreSourceType.Manual, CancellationToken ct = default)
    {
        // SEC-07: Bound single manual transaction magnitude to prevent integer overflow or leaderboard corruption.
        if (points == 0 || points < -10_000 || points > 10_000)
            throw new BadRequestException("Score adjustment points must be non-zero and between -10,000 and 10,000.");

        var studentExists = await db.Students.AnyAsync(s => s.StudentId == studentId, ct);
        if (!studentExists)
            throw new NotFoundException($"Student with ID {studentId} was not found.");

        var tx = new ScoreTransaction
        {
            StudentId = studentId,
            Points = points,
            Reason = reason.Trim(),
            SourceType = sourceType,
            CreatedAt = _time.GetUtcNow().UtcDateTime,
        };

        db.ScoreTransactions.Add(tx);
        await db.SaveChangesAsync(ct);

        if (auditLog is not null)
        {
            await auditLog.RecordAsync(
                "ManualScoreAdjusted",
                "ScoreTransaction",
                tx.TransactionId.ToString(),
                newValues: new { studentId, points, tx.Reason, SourceType = sourceType.ToString() },
                ct: ct);
        }

        return new ScoreTransactionDto(
            tx.TransactionId,
            tx.StudentId,
            tx.Points,
            tx.Reason,
            tx.SourceType,
            tx.CreatedAt);
    }

    #endregion

    #region Campus Leaderboard

    public async Task<PagedResult<LeaderboardEntryDto>> GetLeaderboardAsync(PageRequest page, CancellationToken ct = default)
    {
        var safePageSize = Math.Clamp(page.PageSize, 1, 50);
        var safePage = Math.Max(1, page.Page);
        var total = await db.Students.AsNoTracking().CountAsync(ct);
        var useKeyset = page.HasCursor || safePage == 1;
        var isBackward = page.HasCursor && page.IsBackward;

        var query = db.Students.AsNoTracking();
        if (page.HasCursor)
        {
            var (pts, id) = KeysetCursorCodec.DecodeLongId(page.Cursor!);
            query = isBackward
                ? query.Where(s => s.TotalPoints > pts || (s.TotalPoints == pts && s.StudentId < id))
                : query.Where(s => s.TotalPoints < pts || (s.TotalPoints == pts && s.StudentId > id));
        }

        var ordered = isBackward
            ? query.OrderBy(s => s.TotalPoints).ThenByDescending(s => s.StudentId)
            : query.OrderByDescending(s => s.TotalPoints).ThenBy(s => s.StudentId);

        var skip = (int)Math.Min((long)(safePage - 1) * safePageSize, int.MaxValue);
        var projected = (useKeyset ? ordered.Take(safePageSize + 1) : ordered.Skip(skip).Take(safePageSize))
            .Select(s => new
            {
                s.StudentId,
                s.FirstName,
                s.LastName,
                s.AffiliationType,
                s.City,
                IsEmailVerified = s.EmailVerifiedAtUtc != null,
                FacultyName = s.Faculty != null ? s.Faculty.Name : null,
                UniversityName = s.Faculty != null ? s.Faculty.University.Name : null,
                PhotoUrl = s.Profile != null ? s.Profile.PhotoUrl : null,
                s.TotalPoints
            });

        var scored = await projected.ToListAsync(ct);
        string? nextCursor = null;
        string? prevCursor = null;
        bool hasNext;
        bool hasPrev;

        if (useKeyset)
        {
            (scored, nextCursor, prevCursor, hasNext, hasPrev) = KeysetCursorCodec.FinalizeSlice(
                scored, safePageSize, page.HasCursor, isBackward, x => KeysetCursorCodec.EncodeLongId(x.TotalPoints, x.StudentId));
        }
        else
        {
            hasNext = skip + scored.Count < total;
            hasPrev = safePage > 1 && scored.Count > 0;
            nextCursor = hasNext && scored.Count > 0 ? KeysetCursorCodec.EncodeLongId(scored[^1].TotalPoints, scored[^1].StudentId) : null;
            prevCursor = hasPrev ? KeysetCursorCodec.EncodeLongId(scored[0].TotalPoints, scored[0].StudentId) : null;
        }

        var rankOffset = skip;
        if (page.HasCursor && scored.Count > 0)
        {
            var first = scored[0];
            rankOffset = await db.Students.AsNoTracking().CountAsync(
                s => s.TotalPoints > first.TotalPoints
                    || (s.TotalPoints == first.TotalPoints && s.StudentId < first.StudentId), ct);
        }

        var entries = scored
            .Select((row, index) =>
            {
                var ptsInt = (int)Math.Clamp(row.TotalPoints, int.MinValue, int.MaxValue);
                var metrics = CalculateLevelMetrics(row.StudentId, ptsInt);
                return new LeaderboardEntryDto(
                    Rank: rankOffset + index + 1,
                    row.StudentId,
                    row.FirstName,
                    row.LastName,
                    row.FacultyName ?? AffiliationFormatting.FormatAffiliationLabel(row.AffiliationType),
                    row.UniversityName ?? (string.IsNullOrWhiteSpace(row.City) ? "Egypt Open Community" : $"{row.City} Community"),
                    ptsInt,
                    metrics.Level,
                    row.PhotoUrl,
                    row.IsEmailVerified);
            })
            .ToList();

        return new PagedResult<LeaderboardEntryDto>(entries, safePage, safePageSize, total, nextCursor, prevCursor, hasNext, hasPrev);
    }

    #endregion
}
