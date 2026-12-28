using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Infrastructure.Security;

namespace Muhaasib.Api.Middleware;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class AllowNullBranchContextAttribute : Attribute
{
}

public class BranchContextMiddleware
{
    public const string HeaderName = "X-Branch-Id";
    private readonly RequestDelegate _next;
    public BranchContextMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(
        HttpContext context,
        IAccessScope scope,
        MutableBranchContext branchContext,
        MuhaasibDbContext db)
    {
        if (!scope.IsAuthenticated || context.Request.Path.StartsWithSegments("/api/auth"))
        {
            await _next(context);
            return;
        }

        var isMutation = HttpMethods.IsPost(context.Request.Method)
            || HttpMethods.IsPut(context.Request.Method)
            || HttpMethods.IsPatch(context.Request.Method)
            || HttpMethods.IsDelete(context.Request.Method);

        Guid? branchId = null;
        if (context.Request.Headers.TryGetValue(HeaderName, out var headerVal) && !string.IsNullOrWhiteSpace(headerVal))
        {
            if (!Guid.TryParse(headerVal, out var parsed) || parsed == Guid.Empty)
            {
                throw new DomainException("invalid_branch_id", "X-Branch-Id header must be a valid non-empty UUID.");
            }
            branchId = parsed;
        }
        else
        {
            await using var tx = await db.Database.BeginTransactionAsync(context.RequestAborted);
            var defaultBranch = await db.Set<UserBranch>().IgnoreQueryFilters()
                .Where(ub => ub.UserId == scope.UserId)
                .OrderByDescending(ub => ub.IsDefault)
                .Select(ub => (Guid?)ub.BranchId)
                .FirstOrDefaultAsync(context.RequestAborted);
            await tx.CommitAsync(context.RequestAborted);
            branchId = defaultBranch;
        }

        var allowsNullBranch = context.GetEndpoint()?.Metadata.GetMetadata<AllowNullBranchContextAttribute>() is not null;
        if (branchId is null && isMutation && !allowsNullBranch)
            throw new DomainException("branch_context_required",
                "This operation requires an X-Branch-Id header (no default branch could be determined).");

        if (branchId is not null && !scope.HasBranchAccess(branchId.Value))
            throw new DomainException("forbidden", "You do not have access to the specified branch.");

        branchContext.CurrentBranchId = branchId;
        await _next(context);
    }
}
