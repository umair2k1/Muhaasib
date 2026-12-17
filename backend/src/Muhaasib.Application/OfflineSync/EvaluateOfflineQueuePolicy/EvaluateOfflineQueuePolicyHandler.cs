using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.OfflineSync.EvaluateOfflineQueuePolicy;

public class EvaluateOfflineQueuePolicyHandler : IRequestHandler<EvaluateOfflineQueuePolicyCommand, OfflineQueuePolicyDecisionDto>
{
    public const string ApprovalEntityType = "OfflineQueueOperation";
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IClientRequestContext _clientContext;
    private readonly IBusinessClock _clock;

    public EvaluateOfflineQueuePolicyHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IClientRequestContext clientContext,
        IBusinessClock clock)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _clientContext = clientContext;
        _clock = clock;
    }

    public async Task<OfflineQueuePolicyDecisionDto> Handle(EvaluateOfflineQueuePolicyCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var operationId = request.OperationId?.Trim();
        if (string.IsNullOrWhiteSpace(operationId) || operationId.Length > RequestAttribution.MaxAttributionLength)
            throw new DomainValidationException(
                "invalid_operation_id",
                "OperationId is required and must be 128 characters or fewer.");

        if (request.PendingValue < 0)
            throw new DomainValidationException("invalid_offline_queue_usage", "PendingValue cannot be negative.");
        if (request.PendingCount < 0)
            throw new DomainValidationException("invalid_offline_queue_usage", "PendingCount cannot be negative.");

        var branchId = request.BranchId ?? _branchContext.CurrentBranchId;
        if (branchId.HasValue && !_scope.HasBranchAccess(branchId.Value))
            throw new DomainException("forbidden", "You do not have access to the specified location.");

        var config = await OfflineQueueLimitsSupport.LoadConfigAsync(_db, _scope.TenantId, ct);
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var (effective, effectiveScope) = OfflineQueueLimitsSupport.ResolveEffective(
            config, branchId, deviceId, _scope.UserId);

        var breachedDimensions = new List<string>();
        var hardestUsagePercent = 0m;
        var hasConfiguredDimension = false;

        if (effective.MaxPendingValue.HasValue)
        {
            hasConfiguredDimension = true;
            var limit = effective.MaxPendingValue.Value;
            if (request.PendingValue > limit)
                breachedDimensions.Add("pending_value");
            if (limit > 0)
                hardestUsagePercent = Math.Max(hardestUsagePercent, request.PendingValue * 100m / limit);
            else if (request.PendingValue > 0)
                hardestUsagePercent = 100m;
        }
        if (effective.MaxPendingCount.HasValue)
        {
            hasConfiguredDimension = true;
            var limit = effective.MaxPendingCount.Value;
            if (request.PendingCount > limit)
                breachedDimensions.Add("pending_count");
            if (limit > 0)
                hardestUsagePercent = Math.Max(hardestUsagePercent, request.PendingCount * 100m / limit);
            else if (request.PendingCount > 0)
                hardestUsagePercent = Math.Max(hardestUsagePercent, 100m);
        }
        if (effective.MaxOfflineDurationMinutes.HasValue)
        {
            hasConfiguredDimension = true;
            var limit = effective.MaxOfflineDurationMinutes.Value;
            var offlineMinutes = request.OfflineSince.HasValue
                ? Math.Max(0m, (decimal)(_clock.UtcNow - request.OfflineSince.Value).TotalMinutes)
                : 0m;
            if (offlineMinutes > limit)
                breachedDimensions.Add("offline_duration");
            if (limit > 0)
                hardestUsagePercent = Math.Max(hardestUsagePercent, offlineMinutes * 100m / limit);
            else if (offlineMinutes > 0)
                hardestUsagePercent = Math.Max(hardestUsagePercent, 100m);
        }
        decimal? highestUsage = hasConfiguredDimension ? Math.Round(hardestUsagePercent, 2) : null;

        if (breachedDimensions.Count > 0)
        {
            var approvals = await _db.Set<ApprovalRequest>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.TenantId == _scope.TenantId
                    && a.OperationType == ApprovalOperationTypes.OfflineQueueLimitBreach
                    && a.EntityId == operationId)
                .OrderByDescending(a => a.RequestedAt)
                .Select(a => new { a.Id, a.Decision })
                .ToListAsync(ct);

            var approved = approvals.FirstOrDefault(a => a.Decision == ApprovalDecision.Approved);
            if (approved is not null)
            {
                return new OfflineQueuePolicyDecisionDto(
                    OfflineQueuePolicyDecisions.ApprovedException,
                    Warning: false,
                    HardLimitBreached: true,
                    effectiveScope,
                    effective,
                    breachedDimensions,
                    highestUsage,
                    PendingApprovalRequestId: null,
                    ApprovedExceptionId: approved.Id.ToString(),
                    Reason: "Owner-approved offline queue limit exception " + approved.Id + " recorded for operation " + operationId + ".");
            }

            var pending = approvals.FirstOrDefault(a => a.Decision == ApprovalDecision.Pending);
            var dimensionsLabel = string.Join(", ", breachedDimensions);
            if (pending is not null)
            {
                return new OfflineQueuePolicyDecisionDto(
                    OfflineQueuePolicyDecisions.OwnerReviewRequired,
                    Warning: true,
                    HardLimitBreached: true,
                    effectiveScope,
                    effective,
                    breachedDimensions,
                    highestUsage,
                    PendingApprovalRequestId: pending.Id.ToString(),
                    ApprovedExceptionId: null,
                    Reason: "Offline queue hard limit exceeded (" + dimensionsLabel + "). Owner review request " + pending.Id + " is pending; the operation is retained locally and not uploaded until approved.");
            }

            return new OfflineQueuePolicyDecisionDto(
                OfflineQueuePolicyDecisions.OwnerReviewRequired,
                Warning: true,
                HardLimitBreached: true,
                effectiveScope,
                effective,
                breachedDimensions,
                highestUsage,
                PendingApprovalRequestId: null,
                ApprovedExceptionId: null,
                Reason: "Offline queue hard limit exceeded (" + dimensionsLabel + "). The operation is retained locally; request owner review (" + ApprovalOperationTypes.OfflineQueueLimitBreach + ") before syncing.");
        }

        var warning = hasConfiguredDimension
            && effective.WarningPercent.HasValue
            && highestUsage.HasValue
            && hardestUsagePercent >= effective.WarningPercent.Value;

        if (warning)
        {
            return new OfflineQueuePolicyDecisionDto(
                OfflineQueuePolicyDecisions.Warning,
                Warning: true,
                HardLimitBreached: false,
                effectiveScope,
                effective,
                Array.Empty<string>(),
                highestUsage,
                PendingApprovalRequestId: null,
                ApprovedExceptionId: null,
                Reason: "Offline queue usage is at " + highestUsage + "% of the configured limit. Sync soon to avoid the hard limit.");
        }

        return new OfflineQueuePolicyDecisionDto(
            OfflineQueuePolicyDecisions.WithinLimit,
            Warning: false,
            HardLimitBreached: false,
            effectiveScope,
            effective,
            Array.Empty<string>(),
            highestUsage,
            PendingApprovalRequestId: null,
            ApprovedExceptionId: null,
            Reason: null);
    }
}