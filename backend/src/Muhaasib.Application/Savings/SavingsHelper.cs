using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Savings;

internal sealed record ResolvedSavingsApproval(
    Guid? ApprovalRequestId,
    Guid ApprovedByUserId,
    string ApprovedByDeviceId,
    DateTimeOffset ApprovedAt);

internal static class SavingsHelper
{
    public static string RequireDeviceId(IAccessScope scope, IClientRequestContext? clientContext)
    {
        var deviceId = RequestAttribution.ResolveDeviceId(scope, clientContext);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new DomainValidationException(
                "device_id_required",
                "A non-empty X-Device-Id header is required for savings operations.");
        }

        return deviceId.Trim();
    }

    public static void EnsureOnlineOnly(IClientRequestContext? clientContext, string operationLabel)
    {
        if (clientContext?.IsOfflineSync == true)
        {
            throw new DomainValidationException(
                "offline_approval_not_allowed",
                $"{operationLabel} requires online owner approval and cannot execute offline.");
        }
    }

    public static async Task<Customer> LoadCustomerOrThrowAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid customerId,
        CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "Customer ID is required.");

        return await db.Set<Customer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == customerId, ct)
            ?? throw new DomainValidationException("customer_not_found", $"Customer '{customerId}' was not found.");
    }

    public static async Task<Branch> LoadBranchOrThrowAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid branchId,
        bool requireActive,
        bool requireCashBalance,
        CancellationToken ct)
    {
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID is required.");

        var branch = await db.Set<Branch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == branchId, ct)
            ?? throw new DomainValidationException("branch_not_found", $"Branch '{branchId}' was not found.");

        if (requireActive && !branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Branch '{branch.Name}' is inactive.");

        if (requireCashBalance && !branch.MaintainsCashBalance)
        {
            throw new DomainValidationException(
                "non_shop_location_not_allowed",
                $"Location '{branch.Name}' does not maintain a cash balance for savings cash movements.");
        }

        return branch;
    }

    public static async Task<CustomerSavingsAccount> GetOrCreateActiveAccountAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid customerId,
        Guid actorUserId,
        string? deviceId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var account = await db.Set<CustomerSavingsAccount>()
            .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.CustomerId == customerId, ct);

        if (account is not null)
        {
            if (!account.IsActive)
            {
                throw new DomainValidationException(
                    "savings_account_closed",
                    "This customer's savings account is closed. Reopen it before posting transactions.");
            }
            return account;
        }

        account = CustomerSavingsAccount.Create(tenantId, customerId, actorUserId, deviceId, now);
        await db.Set<CustomerSavingsAccount>().AddAsync(account, ct);
        return account;
    }

    public static async Task<SavingsBalanceBreakdownDto> ComputeBreakdownAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid accountId,
        CancellationToken ct)
    {
        var rows = await db.Set<CustomerSavingsLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.SavingsAccountId == accountId)
            .Select(e => new { e.EntryType, e.Debit, e.Credit })
            .ToListAsync(ct);

        return ComputeBreakdownFromRows(rows.Select(r => (r.EntryType, r.Debit, r.Credit)));
    }

    public static SavingsBalanceBreakdownDto ComputeBreakdownFromRows(
        IEnumerable<(string EntryType, decimal Debit, decimal Credit)> rows)
    {
        decimal openingBalances = 0m;
        decimal deposits = 0m;
        decimal bonuses = 0m;
        decimal transfersIn = 0m;
        decimal redemptionReversals = 0m;
        decimal redemptions = 0m;
        decimal withdrawals = 0m;
        decimal transfersOut = 0m;
        decimal udhaarSettlements = 0m;
        decimal rawBalance = 0m;

        foreach (var (entryType, debit, credit) in rows)
        {
            rawBalance += credit - debit;
            switch (entryType)
            {
                case SavingsLedgerEntryType.OpeningBalance:
                    openingBalances += credit;
                    break;
                case SavingsLedgerEntryType.Deposit:
                    deposits += credit;
                    break;
                case SavingsLedgerEntryType.Bonus:
                    bonuses += credit;
                    break;
                case SavingsLedgerEntryType.TransferIn:
                    transfersIn += credit;
                    break;
                case SavingsLedgerEntryType.RedemptionReversal:
                    redemptionReversals += credit;
                    break;
                case SavingsLedgerEntryType.Redemption:
                    redemptions += debit;
                    break;
                case SavingsLedgerEntryType.Withdrawal:
                    withdrawals += debit;
                    break;
                case SavingsLedgerEntryType.TransferOut:
                    transfersOut += debit;
                    break;
                case SavingsLedgerEntryType.UdhaarSettlement:
                    udhaarSettlements += debit;
                    break;
            }
        }

        var expected = Money.Round2(
            openingBalances + deposits + bonuses + transfersIn + redemptionReversals
            - redemptions - withdrawals - transfersOut - udhaarSettlements);
        var roundedRaw = Money.Round2(rawBalance);
        return new SavingsBalanceBreakdownDto(
            Money.Round2(deposits),
            Money.Round2(bonuses),
            Money.Round2(transfersIn),
            Money.Round2(redemptionReversals),
            Money.Round2(redemptions),
            Money.Round2(withdrawals),
            Money.Round2(transfersOut),
            Money.Round2(udhaarSettlements),
            roundedRaw,
            expected == roundedRaw,
            Money.Round2(openingBalances));
    }

    public static async Task<ResolvedSavingsApproval> ValidateOwnerOrApprovalAsync(
        IAppDbContext db,
        IAccessScope scope,
        string expectedOperationType,
        Guid expectedAccountId,
        decimal expectedAmount,
        Guid? approvalRequestId,
        string deviceId,
        DateTimeOffset now,
        Func<ApprovalRequest, bool>? metadataValidator,
        string mismatchMessage,
        CancellationToken ct)
    {
        if (approvalRequestId.HasValue)
        {
            var approval = await db.Set<ApprovalRequest>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.TenantId == scope.TenantId && a.Id == approvalRequestId.Value, ct);

            if (approval is null
                || approval.OperationType != expectedOperationType
                || approval.Decision != ApprovalDecision.Approved
                || !approval.ApproverUserId.HasValue
                || !approval.DecidedAt.HasValue
                || string.IsNullOrWhiteSpace(approval.ApproverDeviceId)
                || approval.ApproverUserId.Value == approval.RequesterUserId)
            {
                throw new DomainValidationException(
                    "savings_owner_approval_required",
                    $"A valid owner-approved {expectedOperationType} request is required.");
            }

            var approverStillOwner = await UserAccessLoader.IsLiveOwnerAsync(db, scope.TenantId, approval.ApproverUserId.Value, ct);
            if (!approverStillOwner)
            {
                throw new DomainValidationException(
                    "savings_owner_approval_required",
                    "The approver on this request no longer holds active owner privileges.");
            }

            var callerIsOwner = await UserAccessLoader.IsLiveOwnerAsync(db, scope.TenantId, scope.UserId, ct);
            if (!callerIsOwner && approval.RequesterUserId != scope.UserId)
            {
                throw new DomainValidationException(
                    "savings_owner_approval_required",
                    $"Approval request '{approval.Id}' does not belong to the current user.");
            }

            var alreadyUsed = await db.Set<CustomerSavingsLedgerEntry>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(e => e.TenantId == scope.TenantId && e.ApprovalRequestId == approval.Id, ct);
            if (alreadyUsed)
            {
                throw new DomainValidationException(
                    "savings_approval_already_used",
                    "This savings approval request has already been consumed.");
            }

            var entityMatches =
                approval.EntityType.Equals("CustomerSavingsAccount", StringComparison.OrdinalIgnoreCase)
                && Guid.TryParse(approval.EntityId, out var approvedAccountId)
                && approvedAccountId == expectedAccountId;
            var amountMatches = approval.RequestedValue.HasValue && approval.RequestedValue.Value == Money.Round2(expectedAmount);
            var metadataMatches = metadataValidator?.Invoke(approval) ?? true;

            if (!entityMatches || !amountMatches || !metadataMatches)
            {
                throw new DomainValidationException("savings_owner_approval_required", mismatchMessage);
            }

            return new ResolvedSavingsApproval(
                approval.Id,
                approval.ApproverUserId.Value,
                approval.ApproverDeviceId,
                approval.DecidedAt.Value);
        }

        var isOwner = await UserAccessLoader.IsLiveOwnerAsync(db, scope.TenantId, scope.UserId, ct);
        if (!isOwner)
        {
            throw new DomainValidationException(
                "savings_owner_approval_required",
                $"Owner approval ({expectedOperationType}) is required for this operation.");
        }

        return new ResolvedSavingsApproval(null, scope.UserId, deviceId, now);
    }

    public static async Task<SavingsSchemePolicyDto> LoadPolicyAsync(
        IAppDbContext db,
        Guid tenantId,
        CancellationToken ct)
    {
        // Left-join branches because Setting's EF composite key marks BranchId non-nullable
        // while tenant-wide rows store branch_id IS NULL.
        var json = await (
            from s in db.Set<Setting>().IgnoreQueryFilters().AsNoTracking()
            join b in db.Set<Branch>().IgnoreQueryFilters().AsNoTracking()
                on s.BranchId equals b.Id into branchGroup
            from b in branchGroup.DefaultIfEmpty()
            where s.TenantId == tenantId && b == null && s.Key == SavingsLimits.SettingsKey
            select s.ValueJson
        ).FirstOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(json))
        {
            return new SavingsSchemePolicyDto(
                SavingsLimits.DefaultBenefitDiscountPercent,
                SavingsLimits.DefaultAllowDiscountStacking);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new SavingsSchemePolicyDto(SavingsLimits.DefaultBenefitDiscountPercent, SavingsLimits.DefaultAllowDiscountStacking);

            var pct = SavingsLimits.DefaultBenefitDiscountPercent;
            if (TryGetPropertyIgnoreCase(root, "benefitDiscountPercent", out var pctEl) && pctEl.TryGetDecimal(out var parsedPct))
            {
                if (parsedPct is >= 0m and <= 100m)
                    pct = Money.Round2(parsedPct);
            }

            var allowStacking = SavingsLimits.DefaultAllowDiscountStacking;
            if (TryGetPropertyIgnoreCase(root, "allowDiscountStacking", out var stackEl)
                && (stackEl.ValueKind == JsonValueKind.True || stackEl.ValueKind == JsonValueKind.False))
            {
                allowStacking = stackEl.GetBoolean();
            }

            return new SavingsSchemePolicyDto(pct, allowStacking);
        }
        catch (JsonException)
        {
            return new SavingsSchemePolicyDto(
                SavingsLimits.DefaultBenefitDiscountPercent,
                SavingsLimits.DefaultAllowDiscountStacking);
        }
    }

    public static bool TryGetMetadataGuid(ApprovalRequest approval, string propertyName, out Guid value)
    {
        value = Guid.Empty;
        if (!TryGetMetadataString(approval, propertyName, out var str))
            return false;
        return Guid.TryParse(str, out value);
    }

    public static bool TryGetMetadataString(ApprovalRequest approval, string propertyName, out string value)
    {
        value = string.Empty;
        if (string.IsNullOrWhiteSpace(approval.MetadataJson))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(approval.MetadataJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            if (TryGetPropertyIgnoreCase(doc.RootElement, propertyName, out var el)
                && el.ValueKind == JsonValueKind.String)
            {
                var raw = el.GetString();
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    value = raw.Trim();
                    return true;
                }
            }
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        value = default;
        if (obj.ValueKind != JsonValueKind.Object)
            return false;

        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }
        return false;
    }

    public static async Task<decimal> GetCustomerUdhaarBalanceAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid customerId,
        Guid? branchId,
        CancellationToken ct)
    {
        var query = db.Set<CustomerLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.CustomerId == customerId);

        if (branchId.HasValue)
        {
            query = query.Where(e => e.BranchId == branchId.Value);
        }

        var sums = await query
            .GroupBy(_ => 1)
            .Select(g => new { Debit = g.Sum(e => e.Debit), Credit = g.Sum(e => e.Credit) })
            .FirstOrDefaultAsync(ct);

        if (sums is null) return 0m;
        return Money.Round2(Math.Max(0m, sums.Debit - sums.Credit));
    }

    public static async Task<CustomerSavingsAccountDto> MapAccountDtoAsync(
        IAppDbContext db,
        Guid tenantId,
        CustomerSavingsAccount account,
        CancellationToken ct)
    {
        var customer = await db.Set<Customer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.Id == account.CustomerId)
            .Select(c => new { c.Name, c.Phone })
            .FirstOrDefaultAsync(ct);

        var breakdown = await ComputeBreakdownAsync(db, tenantId, account.Id, ct);
        var udhaar = await GetCustomerUdhaarBalanceAsync(db, tenantId, account.CustomerId, branchId: null, ct);

        return new CustomerSavingsAccountDto(
            account.Id,
            account.CustomerId,
            customer?.Name ?? string.Empty,
            customer?.Phone,
            account.Status,
            breakdown.Balance,
            udhaar,
            account.EnrolledAt,
            account.ClosedAt,
            account.UpdatedAt,
            account.RowVersion);
    }

    public static SavingsSchemePolicyDto ParseAndValidatePolicyJson(string valueJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(valueJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new DomainValidationException("invalid_savings_policy", "Savings scheme policy must be a JSON object.");

            var pct = SavingsLimits.DefaultBenefitDiscountPercent;
            if (TryGetPropertyIgnoreCase(root, "benefitDiscountPercent", out var pctEl))
            {
                if (!pctEl.TryGetDecimal(out var parsedPct) || parsedPct < 0m || parsedPct > 100m || decimal.Round(parsedPct, 2) != parsedPct)
                    throw new DomainValidationException("invalid_savings_policy", "benefitDiscountPercent must be between 0 and 100 with at most 2 decimal places.");
                pct = Money.Round2(parsedPct);
            }

            var allowStacking = SavingsLimits.DefaultAllowDiscountStacking;
            if (TryGetPropertyIgnoreCase(root, "allowDiscountStacking", out var stackEl))
            {
                if (stackEl.ValueKind != JsonValueKind.True && stackEl.ValueKind != JsonValueKind.False)
                    throw new DomainValidationException("invalid_savings_policy", "allowDiscountStacking must be a boolean.");
                allowStacking = stackEl.GetBoolean();
            }

            return new SavingsSchemePolicyDto(pct, allowStacking);
        }
        catch (JsonException)
        {
            throw new DomainValidationException("invalid_savings_policy", "Savings scheme policy JSON is malformed.");
        }
    }

    public static string SerializePolicy(SavingsSchemePolicyDto policy) =>
        JsonSerializer.Serialize(policy, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    public static async Task<IReadOnlyList<CustomerSavingsLedgerEntryDto>> MapLedgerDtosAsync(
        IAppDbContext db,
        Guid tenantId,
        IReadOnlyList<CustomerSavingsLedgerEntry> entries,
        bool includeRunningBalance,
        CancellationToken ct,
        decimal openingBalance = 0m)
    {
        if (entries.Count == 0)
            return Array.Empty<CustomerSavingsLedgerEntryDto>();

        var userIds = entries.SelectMany(e => new[] { e.RecordedByUserId, e.ApprovedByUserId ?? Guid.Empty })
            .Where(id => id != Guid.Empty).Distinct().ToList();
        var branchIds = entries.Where(e => e.BranchId.HasValue).Select(e => e.BranchId!.Value).Distinct().ToList();
        var counterpartyIds = entries.Where(e => e.CounterpartyCustomerId.HasValue).Select(e => e.CounterpartyCustomerId!.Value).Distinct().ToList();

        var userNames = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<User>().IgnoreQueryFilters().AsNoTracking()
                .Where(u => u.TenantId == tenantId && userIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        var branchNames = branchIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<Branch>().IgnoreQueryFilters().AsNoTracking()
                .Where(b => b.TenantId == tenantId && branchIds.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        var customerNames = counterpartyIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<Customer>().IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.TenantId == tenantId && counterpartyIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        decimal running = openingBalance;
        var result = new List<CustomerSavingsLedgerEntryDto>(entries.Count);
        foreach (var e in entries)
        {
            if (includeRunningBalance)
                running = Money.Round2(running + e.Credit - e.Debit);

            result.Add(new CustomerSavingsLedgerEntryDto(
                e.Id,
                e.SavingsAccountId,
                e.CustomerId,
                e.BranchId,
                e.BranchId.HasValue ? branchNames.GetValueOrDefault(e.BranchId.Value) : null,
                e.EntryType,
                e.Debit,
                e.Credit,
                includeRunningBalance ? running : 0m,
                e.EntryDate,
                e.PaymentMode,
                e.PaymentAccountId,
                e.Reference,
                e.Notes,
                e.SaleId,
                e.CounterpartyCustomerId,
                e.CounterpartyCustomerId.HasValue ? customerNames.GetValueOrDefault(e.CounterpartyCustomerId.Value) : null,
                e.TransferGroupId,
                e.ReversedEntryId,
                e.ApprovalRequestId,
                e.ApprovedByUserId,
                e.ApprovedByUserId.HasValue ? userNames.GetValueOrDefault(e.ApprovedByUserId.Value) : null,
                e.ApprovedAt,
                e.RecordedByUserId,
                userNames.GetValueOrDefault(e.RecordedByUserId, string.Empty),
                e.DeviceId,
                e.OperationId,
                e.CreatedAt));
        }

        return result;
    }
}
