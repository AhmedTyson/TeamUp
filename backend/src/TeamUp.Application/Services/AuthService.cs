// Date: 2026-11-21
// Purpose: Authentication service with SecurityStamp revocation, 15-minute reset expiry, and tenant-scoped org_admin JWT claims (STRIDE THR-S-03, THR-E-01, THR-E-02).

using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeamUp.Application.Auth;
using TeamUp.Application.Common;
using TeamUp.Application.Common.Caching;
using TeamUp.Application.Common.Exceptions;
using TeamUp.Application.Common.Interfaces;
using TeamUp.Application.Common.Security;
using TeamUp.Domain.Entities;
using TeamUp.Domain.Enums;

namespace TeamUp.Application.Services;

public sealed partial class AuthService(
    IAppDbContext db,
    IJwtTokenService jwt,
    IPasswordHasher<Student> hasher,
    IEmailSender emailSender,
    IOptions<JwtOptions> jwtOptions,
    IOrganizationAuthorizationService orgAuth,
    ISecurityStampValidator stampValidator,
    ILogger<AuthService> logger,
    TimeProvider? timeProvider = null) : IAuthService
{
    #region Logging & Configuration

    [LoggerMessage(Level = LogLevel.Warning, Message = "Login rejected for StudentId {StudentId}: account in temporary lockout.")]
    private static partial void LogLoginRejectedLocked(ILogger logger, int studentId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "StudentId {StudentId} reached {Count} failed logins; locked for {Seconds}s.")]
    private static partial void LogAccountLockedOut(ILogger logger, int studentId, int count, int seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refresh token reuse detected for StudentId {StudentId}; session revoked.")]
    private static partial void LogRefreshTokenReuseDetected(ILogger logger, int studentId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Initial verification email dispatch failed for StudentId {StudentId}; registration still succeeded.")]
    private static partial void LogInitialVerificationDispatchFailed(ILogger logger, int studentId, Exception exception);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    /// <summary>Failures allowed before escalating per-account delays start.</summary>
    public const int FreeFailedLoginAttempts = 5;
    public static readonly TimeSpan MaxLockout = TimeSpan.FromMinutes(15);
    /// <summary>A just-rotated token presented again within this window is treated as a client race, not theft.</summary>
    public static readonly TimeSpan RefreshReuseGrace = TimeSpan.FromSeconds(10);

    private static readonly Student DummyStudent = new() { Email = "dummy@teamup.invalid" };
    private static readonly string DummyPasswordHash =
        new PasswordHasher<Student>().HashPassword(DummyStudent, "DummyConstantTimePaddingPassword!2026");

    private readonly JwtOptions _jwtOptions = jwtOptions.Value;

    #endregion

    #region Registration & Login

    public async Task<AuthResponse> RegisterAsync(RegisterRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.Password))
            throw new BadRequestException("Email and password are required.");

        var email = req.Email.Trim().ToLowerInvariant();

        if (await db.Students.AnyAsync(s => s.Email == email, ct))
            throw new ConflictException("A student with this email address already exists.");

        Faculty? faculty = null;
        if (req.FacultyId is > 0)
        {
            faculty = await db.Faculties
                .AsNoTracking()
                .Include(f => f.University)
                .FirstOrDefaultAsync(f => f.FacultyId == req.FacultyId.Value, ct)
                ?? throw new NotFoundException($"Faculty with ID {req.FacultyId} was not found.");
        }
        else if (req.AffiliationType == AffiliationType.UniversityStudent)
        {
            throw new BadRequestException("A valid Faculty ID is required for university students.");
        }

        var city = string.IsNullOrWhiteSpace(req.City) ? null : req.City.Trim();
        var utcNow = _time.GetUtcNow().UtcDateTime;
        var rawRefreshToken = jwt.GenerateRefreshToken();
        var rawVerificationToken = jwt.GenerateRefreshToken();
        var verificationExpiryMinutes = Math.Clamp(_jwtOptions.EmailVerificationTokenMinutes, 15, 1440);
        var student = new Student
        {
            Email = email,
            FirstName = req.FirstName.Trim(),
            LastName = req.LastName.Trim(),
            AcademicYear = req.AcademicYear,
            FacultyId = faculty?.FacultyId,
            AffiliationType = req.AffiliationType,
            City = city,
            Role = UserRole.Student,
            EmailNotificationsEnabled = req.EmailNotificationsEnabled,
            ReceiveLeaderboardDigests = req.EmailNotificationsEnabled && req.ReceiveLeaderboardDigests,
            ReceiveProjectMatchEmails = req.EmailNotificationsEnabled && req.ReceiveProjectMatchEmails,
            SecurityStamp = Guid.NewGuid(),
            RefreshToken = jwt.HashToken(rawRefreshToken),
            RefreshTokenExpiresAt = utcNow.AddDays(_jwtOptions.RefreshTokenDays),
            EmailVerificationToken = jwt.HashToken(rawVerificationToken),
            EmailVerificationTokenExpiresAt = utcNow.AddMinutes(verificationExpiryMinutes),
        };
        student.PasswordHash = hasher.HashPassword(student, req.Password);

        db.Students.Add(student);
        await db.SaveChangesAsync(ct);

        student.Faculty = faculty;

        try
        {
            await emailSender.SendEmailVerificationAsync(
                new EmailVerificationMessage(
                    student.Email,
                    student.FirstName,
                    AffiliationFormatting.GetUniversityDisplay(student),
                    AffiliationFormatting.GetFacultyDisplay(student),
                    rawVerificationToken,
                    verificationExpiryMinutes),
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogInitialVerificationDispatchFailed(logger, student.StudentId, ex);
        }

        var (accessToken, expiresAt) = jwt.GenerateAccessToken(
            student.StudentId,
            student.Email,
            student.Role.ToString(),
            $"{student.FirstName} {student.LastName}",
            student.SecurityStamp,
            []);

        var summary = new StudentSummaryDto(
            student.StudentId, student.FirstName, student.LastName, student.Email,
            student.AcademicYear, student.Role.ToString(),
            student.FacultyId,
            AffiliationFormatting.GetFacultyDisplay(student),
            AffiliationFormatting.GetUniversityDisplay(student),
            null,
            student.ShowEmailInDirectory,
            student.EmailNotificationsEnabled,
            student.ReceiveLeaderboardDigests,
            student.ReceiveProjectMatchEmails,
            student.AffiliationType,
            student.City,
            student.IsEmailVerified);

        return new AuthResponse(accessToken, rawRefreshToken, expiresAt, summary);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.Password))
            throw new BadRequestException("Email and password are required.");

        var email = req.Email.Trim().ToLowerInvariant();

        var student = await db.Students
            .Include(s => s.Faculty!)
            .ThenInclude(f => f.University)
            .Include(s => s.Profile)
            .FirstOrDefaultAsync(s => s.Email == email, ct);

        if (student is null)
        {
            hasher.VerifyHashedPassword(DummyStudent, DummyPasswordHash, req.Password);
            throw new UnauthorizedException("Invalid email or password.");
        }

        // Escalating per-account delay (not a permanent lockout, so it cannot be abused for lasting DoS).
        // The response is identical to a wrong password so lockout state does not reveal the account.
        if (student.LockoutEndUtc is { } lockedUntil && lockedUntil > _time.GetUtcNow().UtcDateTime)
        {
            hasher.VerifyHashedPassword(DummyStudent, DummyPasswordHash, req.Password);
            LogLoginRejectedLocked(logger, student.StudentId);
            throw new UnauthorizedException("Invalid email or password.");
        }

        var result = hasher.VerifyHashedPassword(student, student.PasswordHash, req.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            student.FailedLoginCount++;
            if (student.FailedLoginCount > FreeFailedLoginAttempts)
            {
                var exponent = Math.Min(student.FailedLoginCount - FreeFailedLoginAttempts - 1, 10);
                var delay = TimeSpan.FromSeconds(Math.Min(30 * Math.Pow(2, exponent), MaxLockout.TotalSeconds));
                student.LockoutEndUtc = _time.GetUtcNow().UtcDateTime.Add(delay);
                LogAccountLockedOut(logger, student.StudentId, student.FailedLoginCount, (int)delay.TotalSeconds);
            }
            await db.SaveChangesAsync(ct);
            throw new UnauthorizedException("Invalid email or password.");
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            // SEC-12: Transparently upgrade password hashes when ASP.NET Identity iteration count increases.
            student.PasswordHash = hasher.HashPassword(student, req.Password);
        }

        student.FailedLoginCount = 0;
        student.LockoutEndUtc = null;

        if (student.SecurityStamp == Guid.Empty)
            student.SecurityStamp = Guid.NewGuid();

        var adminOrgIds = await orgAuth.GetAdminOrganizationIdsAsync(student.StudentId, ct);
        var (accessToken, expiresAt) = jwt.GenerateAccessToken(
            student.StudentId,
            student.Email,
            student.Role.ToString(),
            $"{student.FirstName} {student.LastName}",
            student.SecurityStamp,
            adminOrgIds);

        var rawRefreshToken = jwt.GenerateRefreshToken();
        student.RefreshToken = jwt.HashToken(rawRefreshToken);
        student.RefreshTokenExpiresAt = _time.GetUtcNow().UtcDateTime.AddDays(_jwtOptions.RefreshTokenDays);
        student.PreviousRefreshToken = null;
        student.PreviousRefreshTokenRotatedAt = null;
        await db.SaveChangesAsync(ct);

        var summary = new StudentSummaryDto(
            student.StudentId, student.FirstName, student.LastName, student.Email,
            student.AcademicYear, student.Role.ToString(),
            student.FacultyId,
            AffiliationFormatting.GetFacultyDisplay(student),
            AffiliationFormatting.GetUniversityDisplay(student),
            student.Profile?.PhotoUrl,
            student.ShowEmailInDirectory,
            student.EmailNotificationsEnabled,
            student.ReceiveLeaderboardDigests,
            student.ReceiveProjectMatchEmails,
            student.AffiliationType,
            student.City,
            student.IsEmailVerified);

        return new AuthResponse(accessToken, rawRefreshToken, expiresAt, summary);
    }

    #endregion

    #region Session Refresh & Logout

    public async Task<AuthResponse> RefreshTokenAsync(RefreshTokenRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.RefreshToken))
            throw new BadRequestException("Refresh token is required.");

        var hashedToken = jwt.HashToken(req.RefreshToken.Trim());

        var student = await db.Students
            .Include(s => s.Faculty!)
            .ThenInclude(f => f.University)
            .Include(s => s.Profile)
            .FirstOrDefaultAsync(s => s.RefreshToken == hashedToken, ct);

        if (student is null)
        {
            var wasRotated = await HandlePossibleRefreshReuseAsync(hashedToken, ct);
            if (wasRotated)
            {
                throw new UnauthorizedException(
                    "Your session expired or was signed in from another device. Please sign in again.");
            }
            throw new UnauthorizedException("Invalid or expired refresh token.");
        }

        if (student.RefreshTokenExpiresAt is null || student.RefreshTokenExpiresAt <= _time.GetUtcNow().UtcDateTime)
            throw new UnauthorizedException("Invalid or expired refresh token.");

        if (student.SecurityStamp == Guid.Empty)
            student.SecurityStamp = Guid.NewGuid();

        var adminOrgIds = await orgAuth.GetAdminOrganizationIdsAsync(student.StudentId, ct);
        var (accessToken, expiresAt) = jwt.GenerateAccessToken(
            student.StudentId,
            student.Email,
            student.Role.ToString(),
            $"{student.FirstName} {student.LastName}",
            student.SecurityStamp,
            adminOrgIds);

        var rawRefreshToken = jwt.GenerateRefreshToken();
        student.PreviousRefreshToken = student.RefreshToken;
        student.PreviousRefreshTokenRotatedAt = _time.GetUtcNow().UtcDateTime;
        student.RefreshToken = jwt.HashToken(rawRefreshToken);
        student.RefreshTokenExpiresAt = _time.GetUtcNow().UtcDateTime.AddDays(_jwtOptions.RefreshTokenDays);
        await db.SaveChangesAsync(ct);

        var summary = new StudentSummaryDto(
            student.StudentId, student.FirstName, student.LastName, student.Email,
            student.AcademicYear, student.Role.ToString(),
            student.FacultyId,
            AffiliationFormatting.GetFacultyDisplay(student),
            AffiliationFormatting.GetUniversityDisplay(student),
            student.Profile?.PhotoUrl,
            student.ShowEmailInDirectory,
            student.EmailNotificationsEnabled,
            student.ReceiveLeaderboardDigests,
            student.ReceiveProjectMatchEmails,
            student.AffiliationType,
            student.City,
            student.IsEmailVerified);

        return new AuthResponse(accessToken, rawRefreshToken, expiresAt, summary);
    }

    /// <summary>
    /// A token that is no longer current but equals the previous generation was already rotated. Outside the short
    /// race grace window that means a stale copy is being replayed, so the whole session is revoked (RFC 6819 5.2.2.3).
    /// </summary>
    private async Task<bool> HandlePossibleRefreshReuseAsync(string hashedToken, CancellationToken ct)
    {
        var victim = await db.Students.FirstOrDefaultAsync(s => s.PreviousRefreshToken == hashedToken, ct);
        if (victim is null || victim.PreviousRefreshTokenRotatedAt is null)
            return false;

        if (_time.GetUtcNow().UtcDateTime - victim.PreviousRefreshTokenRotatedAt.Value <= RefreshReuseGrace)
            return true;

        LogRefreshTokenReuseDetected(logger, victim.StudentId);
        victim.RefreshToken = null;
        victim.RefreshTokenExpiresAt = null;
        victim.PreviousRefreshToken = null;
        victim.PreviousRefreshTokenRotatedAt = null;
        victim.SecurityStamp = Guid.NewGuid();
        await db.SaveChangesAsync(ct);
        stampValidator.Invalidate(victim.StudentId);
        return true;
    }

    public async Task LogoutAsync(int studentId, CancellationToken ct = default)
    {
        var student = await db.Students.FirstOrDefaultAsync(s => s.StudentId == studentId, ct);
        if (student is not null)
        {
            student.RefreshToken = null;
            student.RefreshTokenExpiresAt = null;
            student.PreviousRefreshToken = null;
            student.PreviousRefreshTokenRotatedAt = null;
            student.SecurityStamp = Guid.NewGuid();
            await db.SaveChangesAsync(ct);
            stampValidator.Invalidate(studentId);
        }
    }

    #endregion

    #region Password Recovery

    public async Task<ForgotPasswordResponse> ForgotPasswordAsync(ForgotPasswordRequest req, CancellationToken ct = default)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        var student = await db.Students.FirstOrDefaultAsync(s => s.Email == email, ct);

        if (student is not null)
        {
            var rawResetToken = jwt.GenerateRefreshToken();
            student.PasswordResetToken = jwt.HashToken(rawResetToken);
            student.PasswordResetTokenExpiresAt = _time.GetUtcNow().UtcDateTime.AddMinutes(Math.Clamp(_jwtOptions.PasswordResetTokenMinutes, 5, 60));
            await db.SaveChangesAsync(ct);

            await emailSender.SendPasswordResetEmailAsync(student.Email, rawResetToken, ct);
        }

        return new ForgotPasswordResponse("If your email is registered, a password reset link has been dispatched.");
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest req, CancellationToken ct = default)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        var student = await db.Students.FirstOrDefaultAsync(s => s.Email == email, ct)
            ?? throw new UnauthorizedException("Invalid or expired password reset token.");

        var incomingHash = jwt.HashToken(req.Token.Trim());

        if (string.IsNullOrWhiteSpace(student.PasswordResetToken) ||
            !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(student.PasswordResetToken),
                Encoding.UTF8.GetBytes(incomingHash)) ||
            student.PasswordResetTokenExpiresAt is null ||
            student.PasswordResetTokenExpiresAt <= _time.GetUtcNow().UtcDateTime)
        {
            throw new UnauthorizedException("Invalid or expired password reset token.");
        }

        student.PasswordHash = hasher.HashPassword(student, req.NewPassword);
        student.PasswordResetToken = null;
        student.PasswordResetTokenExpiresAt = null;

        // Immediately invalidate all active access & refresh tokens on password change (STRIDE THR-E-02)
        student.RefreshToken = null;
        student.RefreshTokenExpiresAt = null;
        student.PreviousRefreshToken = null;
        student.PreviousRefreshTokenRotatedAt = null;
        student.FailedLoginCount = 0;
        student.LockoutEndUtc = null;
        student.SecurityStamp = Guid.NewGuid();

        await db.SaveChangesAsync(ct);
        stampValidator.Invalidate(student.StudentId);
    }

    #endregion

    #region Email Verification

    public async Task<SendVerificationEmailResponse> SendVerificationEmailAsync(int studentId, CancellationToken ct = default)
    {
        var student = await db.Students
            .Include(s => s.Faculty!)
            .ThenInclude(f => f.University)
            .FirstOrDefaultAsync(s => s.StudentId == studentId, ct)
            ?? throw new NotFoundException($"Student with ID {studentId} was not found.");

        if (student.IsEmailVerified)
            return new SendVerificationEmailResponse("Your campus email is already verified.", AlreadyVerified: true);

        var utcNow = _time.GetUtcNow().UtcDateTime;
        var expiresMinutes = Math.Clamp(_jwtOptions.EmailVerificationTokenMinutes, 15, 1440);
        var rawToken = jwt.GenerateRefreshToken();

        student.EmailVerificationToken = jwt.HashToken(rawToken);
        student.EmailVerificationTokenExpiresAt = utcNow.AddMinutes(expiresMinutes);
        await db.SaveChangesAsync(ct);

        await emailSender.SendEmailVerificationAsync(
            new EmailVerificationMessage(
                student.Email,
                student.FirstName,
                AffiliationFormatting.GetUniversityDisplay(student),
                AffiliationFormatting.GetFacultyDisplay(student),
                rawToken,
                expiresMinutes),
            ct);

        return new SendVerificationEmailResponse("A verification link has been sent to your registered email address.", AlreadyVerified: false);
    }

    public async Task VerifyEmailAsync(VerifyEmailRequest req, CancellationToken ct = default)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        var student = await db.Students.FirstOrDefaultAsync(s => s.Email == email, ct)
            ?? throw new UnauthorizedException("Invalid or expired email verification link.");

        // SEC-06: Validate token BEFORE revealing whether an account is already verified (prevents email enumeration).
        var incomingHash = jwt.HashToken(req.Token.Trim());
        var utcNow = _time.GetUtcNow().UtcDateTime;

        if (string.IsNullOrWhiteSpace(student.EmailVerificationToken) ||
            !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(student.EmailVerificationToken),
                Encoding.UTF8.GetBytes(incomingHash)) ||
            student.EmailVerificationTokenExpiresAt is null ||
            student.EmailVerificationTokenExpiresAt <= utcNow)
        {
            throw new UnauthorizedException("Invalid or expired email verification link.");
        }

        if (student.IsEmailVerified)
            return;

        student.EmailVerifiedAtUtc = utcNow;
        student.EmailVerificationToken = null;
        student.EmailVerificationTokenExpiresAt = null;
        await db.SaveChangesAsync(ct);
    }

    #endregion
}
