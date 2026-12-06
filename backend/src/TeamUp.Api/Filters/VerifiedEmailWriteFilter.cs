// Date: 2026-12-06
// Purpose: Configurable MVC action filter requiring verified campus email before mutating writes when Security:RequireVerifiedEmailForWrites is enabled (SEC-11).

using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeamUp.Application.Common.Exceptions;
using TeamUp.Application.Common.Interfaces;
using TeamUp.Application.Common.Security;
using TeamUp.Domain.Enums;

namespace TeamUp.Api.Filters;

public sealed class VerifiedEmailWriteFilter(
    IOptions<SecurityPolicyOptions> options,
    IAppDbContext db) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!options.Value.RequireVerifiedEmailForWrites)
        {
            await next();
            return;
        }

        var req = context.HttpContext.Request;
        if (HttpMethods.IsGet(req.Method) || HttpMethods.IsHead(req.Method) || HttpMethods.IsOptions(req.Method))
        {
            await next();
            return;
        }

        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            await next();
            return;
        }

        if (string.Equals(user.UserRole, nameof(UserRole.PlatformAdmin), StringComparison.OrdinalIgnoreCase))
        {
            await next();
            return;
        }

        var path = req.Path;
        if (path.StartsWithSegments("/api/v1/auth", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/api/v1/client-errors", StringComparison.OrdinalIgnoreCase))
        {
            await next();
            return;
        }

        var studentId = user.StudentId;
        if (studentId > 0)
        {
            var isVerified = await db.Students.AsNoTracking()
                .AnyAsync(s => s.StudentId == studentId && s.EmailVerifiedAtUtc != null, context.HttpContext.RequestAborted);
            if (!isVerified)
                throw new ForbiddenException("Please verify your email address before making changes.");
        }

        await next();
    }
}
