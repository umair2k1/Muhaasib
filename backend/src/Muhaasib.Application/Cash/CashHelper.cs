using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Cash;

public static class CashHelper
{
    public const string BalanceSourceAccountLedger = "FinancialAccountLedger";
    public const string BalanceSourceWorkerCashLedger = "WorkerCashLedger";
    public const string BalanceSourceSupplierLedger = "SupplierLedger";
    public const string BalanceSourceSavingsLedger = "CustomerSavingsLedger";

    public static string RequireDeviceId(IAccessScope scope, IClientRequestContext? clientContext)
    {
        if (clientContext?.HasOversizedOperationId == true)
        {
            throw new DomainValidationException(
                "invalid_operation_id",
                $"X-Operation-Id must not exceed {RequestAttribution.MaxAttributionLength} characters.");
        }

        var deviceId = RequestAttribution.ResolveDeviceId(scope, clientContext);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new DomainValidationException(
                "device_id_required",
                "A non-empty device identifier is required for cash and financial account operations.");
        }

        return deviceId;
    }

    public static void EnsureOnlineOnly(IClientRequestContext? clientContext, string actionLabel)
    {
        if (clientContext?.IsOfflineSync == true)
        {
            throw new DomainValidationException(
                "offline_approval_not_allowed",
                $"{actionLabel} is online-only and cannot be executed from offline sync.");
        }
    }

    public static async Task EnsureBranchAccessibleAsync(
        IAppDbContext db,
        IAccessScope scope,
        Guid branchId,
        CancellationToken ct)
    {
        if (!scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        if (scope.AllBranches || await UserAccessLoader.IsLiveOwnerAsync(db, scope.TenantId, scope.UserId, ct))
            return;

        if (!scope.BranchIds.Contains(branchId))
        {
            throw new DomainException("forbidden", "You do not have access to this branch.");
        }
    }

    public static async Task<Branch> LoadTenantBranchOrThrowAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid branchId,
        bool requireActive,
        bool requireCashBalance,
        CancellationToken ct)
    {
        var branch = await db.Set<Branch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == branchId, ct)
            ?? throw new DomainValidationException("branch_not_found", $"Branch '{branchId}' was not found.");

        if (requireActive && !branch.IsActive)
        {
            throw new DomainValidationException("branch_inactive", $"Branch '{branch.Name}' is inactive.");
        }

        if (requireCashBalance && !branch.MaintainsCashBalance)
        {
            throw new DomainValidationException(
                "non_shop_location_not_allowed",
                $"Location '{branch.Name}' does not maintain a cash balance.");
        }

        return branch;
    }

    public static readonly IReadOnlySet<string> ReservedControlCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "CLR-PENDING",
        "CLR-CARD",
        "CTL-SUP-PAY",
        "CTL-SAV-LIAB"
    };

    public static bool IsReservedSystemCode(string normalizedCode)
        => ReservedControlCodes.Contains(normalizedCode)
            || normalizedCode.StartsWith("CASH-", StringComparison.OrdinalIgnoreCase);

    public static async Task<bool> HasLiveOwnerOrPermissionAsync(
        IReportingDbContext db,
        Guid tenantId,
        Guid userId,
        string permissionCode,
        CancellationToken ct)
    {
        var ownerRows = await (
            from ura in db.Set<UserRoleAssignment>().IgnoreQueryFilters().AsNoTracking()
            join r in db.Set<Role>().IgnoreQueryFilters().AsNoTracking() on ura.RoleId equals r.Id
            join b in db.Set<Branch>().IgnoreQueryFilters().AsNoTracking() on ura.BranchId equals b.Id into branchGroup
            from b in branchGroup.DefaultIfEmpty()
            where r.TenantId == tenantId && ura.UserId == userId && r.IsOwner
            select new { BranchId = b == null ? (Guid?)null : b.Id })
            .ToListAsync(ct);

        if (ownerRows.Any(x => x.BranchId == null))
        {
            return true;
        }

        return await db.Set<UserRoleAssignment>().IgnoreQueryFilters().AsNoTracking()
            .Join(db.Set<Role>().IgnoreQueryFilters().AsNoTracking(),
                ura => ura.RoleId,
                r => r.Id,
                (ura, r) => new { ura.UserId, ura.RoleId, r.TenantId })
            .Where(x => x.TenantId == tenantId && x.UserId == userId)
            .Join(db.Set<RolePermission>().IgnoreQueryFilters().AsNoTracking(),
                x => x.RoleId,
                rp => rp.RoleId,
                (_, rp) => rp.PermissionCode)
            .AnyAsync(code => code == permissionCode, ct);
    }

    private static async Task<string> ResolveAvailableSystemCodeAsync(
        IAppDbContext db,
        Guid tenantId,
        string baseCode,
        CancellationToken ct)
    {
        var candidate = baseCode;
        var suffix = 2;
        while (await db.Set<FinancialAccount>().IgnoreQueryFilters().AsNoTracking()
                   .AnyAsync(a => a.TenantId == tenantId && a.Code == candidate, ct)
               || db.ChangeTracker.Entries<FinancialAccount>()
                   .Any(e => e.Entity.TenantId == tenantId && e.Entity.Code == candidate))
        {
            var suffixText = $"-{suffix++}";
            var maxPrefix = Math.Max(1, CashLimits.MaxCodeLength - suffixText.Length);
            candidate = $"{baseCode[..Math.Min(baseCode.Length, maxPrefix)]}{suffixText}";
        }
        return candidate;
    }

    /// <summary>
    /// Ensures the tenant has its canonical ShopCash account for the given branch (checking ChangeTracker first).
    /// Safe inside transactions with unique indexes and resolves legacy code collisions cleanly.
    /// </summary>
    public static async Task<FinancialAccount> EnsureShopCashAccountAsync(
        IAppDbContext db,
        Guid tenantId,
        Branch branch,
        Guid actorUserId,
        DateTimeOffset now,
        string? deviceId,
        CancellationToken ct)
    {
        var tracked = db.ChangeTracker.Entries<FinancialAccount>()
            .FirstOrDefault(e => e.Entity.TenantId == tenantId
                && e.Entity.AccountType == FinancialAccountType.ShopCash
                && e.Entity.BranchId == branch.Id);
        if (tracked is not null)
            return tracked.Entity;

        var existing = await db.Set<FinancialAccount>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.TenantId == tenantId
                && a.AccountType == FinancialAccountType.ShopCash
                && a.BranchId == branch.Id, ct);
        if (existing is not null)
            return existing;

        var code = await ResolveAvailableSystemCodeAsync(db, tenantId, $"CASH-{branch.Code.ToUpperInvariant()}", ct);
        var account = FinancialAccount.Create(
            tenantId,
            code,
            $"{branch.Name} Cash",
            FinancialAccountType.ShopCash,
            actorUserId,
            now,
            branchId: branch.Id,
            isSystem: true,
            deviceId: deviceId);

        await db.Set<FinancialAccount>().AddAsync(account, ct);
        return account;
    }

    /// <summary>
    /// Ensures the tenant's system <see cref="FinancialAccountType.PendingVerificationClearing"/>
    /// account (<c>CLR-PENDING</c>) exists and returns it for offline UPI/card routing.
    /// </summary>
    public static async Task<FinancialAccount> EnsurePendingVerificationClearingAccountAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid actorUserId,
        DateTimeOffset now,
        string? deviceId,
        CancellationToken ct)
    {
        var tracked = db.ChangeTracker.Entries<FinancialAccount>()
            .Select(e => e.Entity)
            .FirstOrDefault(a => a.TenantId == tenantId
                && a.IsSystem
                && a.BranchId == null
                && a.AccountType == FinancialAccountType.PendingVerificationClearing);
        if (tracked is not null)
            return tracked;

        var existing = await db.Set<FinancialAccount>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == tenantId
                && a.IsSystem
                && a.BranchId == null
                && a.AccountType == FinancialAccountType.PendingVerificationClearing, ct);
        if (existing is not null)
            return existing;

        await EnsureSystemControlAccountsAsync(db, tenantId, actorUserId, now, deviceId, ct);

        var created = db.ChangeTracker.Entries<FinancialAccount>()
            .Select(e => e.Entity)
            .FirstOrDefault(a => a.TenantId == tenantId
                && a.IsSystem
                && a.BranchId == null
                && a.AccountType == FinancialAccountType.PendingVerificationClearing);
        if (created is not null)
            return created;

        return await db.Set<FinancialAccount>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstAsync(a => a.TenantId == tenantId
                && a.IsSystem
                && a.BranchId == null
                && a.AccountType == FinancialAccountType.PendingVerificationClearing, ct);
    }

    /// <summary>
    /// Ensures the tenant's built-in clearing and control accounts exist (idempotent).
    /// Uses fallback code suffixes if a legacy account already occupies the canonical code.
    /// </summary>
    public static async Task EnsureSystemControlAccountsAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid actorUserId,
        DateTimeOffset now,
        string? deviceId,
        CancellationToken ct)
    {
        var existingTypes = await db.Set<FinancialAccount>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.IsSystem)
            .Select(a => new { a.AccountType, a.BranchId })
            .ToListAsync(ct);

        var tracked = db.ChangeTracker.Entries<FinancialAccount>()
            .Where(e => e.Entity.TenantId == tenantId && e.Entity.IsSystem)
            .Select(e => new { e.Entity.AccountType, e.Entity.BranchId })
            .ToList();

        var existingKeys = existingTypes.Concat(tracked)
            .Select(x => (x.AccountType, x.BranchId))
            .ToHashSet();

        var defaults = new (string Type, string Code, string Name)[]
        {
            (FinancialAccountType.PendingVerificationClearing, "CLR-PENDING", "Pending Verification Clearing"),
            (FinancialAccountType.CardClearing, "CLR-CARD", "Card Settlement Clearing"),
            (FinancialAccountType.SupplierPayables, "CTL-SUP-PAY", "Supplier Payables"),
            (FinancialAccountType.CustomerSavingsLiability, "CTL-SAV-LIAB", "Customer Savings Liabilities"),
        };

        foreach (var (type, code, name) in defaults)
        {
            if (existingKeys.Contains((type, null)))
                continue;

            var availableCode = await ResolveAvailableSystemCodeAsync(db, tenantId, code, ct);
            var acct = FinancialAccount.Create(
                tenantId,
                availableCode,
                name,
                type,
                actorUserId,
                now,
                branchId: null,
                isSystem: true,
                deviceId: deviceId);
            await db.Set<FinancialAccount>().AddAsync(acct, ct);
            existingKeys.Add((type, null));
        }

        var cashBranches = await db.Set<Branch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.IsActive && b.MaintainsCashBalance)
            .ToListAsync(ct);

        foreach (var branch in cashBranches)
        {
            if (existingKeys.Contains((FinancialAccountType.ShopCash, branch.Id)))
                continue;

            await EnsureShopCashAccountAsync(db, tenantId, branch, actorUserId, now, deviceId, ct);
            existingKeys.Add((FinancialAccountType.ShopCash, branch.Id));
        }
    }

    /// <summary>
    /// Appends a linked <see cref="FinancialAccountLedgerEntry"/> when a receipt/payment explicitly
    /// targets a <see cref="FinancialAccount"/> so account balances and statements stay authoritative.
    /// </summary>
    public static async Task RecordPaymentAccountEntryAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid? paymentAccountId,
        Guid? branchId,
        bool isInflow,
        decimal amount,
        DateOnly entryDate,
        string refType,
        string refId,
        string? notes,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt,
        CancellationToken ct)
    {
        if (!paymentAccountId.HasValue || amount <= 0m)
            return;

        var entry = FinancialAccountLedgerEntry.CreateSingle(
            tenantId,
            paymentAccountId.Value,
            branchId,
            isInflow ? FinancialAccountLedgerEntryType.PaymentIn : FinancialAccountLedgerEntryType.PaymentOut,
            amount,
            entryDate,
            refType,
            refId,
            notes,
            recordedByUserId,
            deviceId,
            operationId,
            createdAt);

        await db.Set<FinancialAccountLedgerEntry>().AddAsync(entry, ct);
    }

    /// <summary>
    /// Validates an explicitly supplied <paramref name="paymentAccountId"/> against the tenant,
    /// active status, payment mode, and branch (for <see cref="FinancialAccountType.ShopCash"/>).
    /// </summary>
    public static async Task<FinancialAccount?> ValidateOptionalPaymentAccountAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid? paymentAccountId,
        string? paymentMode,
        Guid? branchId,
        CancellationToken ct)
    {
        if (!paymentAccountId.HasValue)
            return null;

        if (paymentAccountId.Value == Guid.Empty)
            throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");

        var account = await db.Set<FinancialAccount>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.Id == paymentAccountId.Value, ct)
            ?? throw new DomainValidationException("financial_account_not_found", $"Financial account '{paymentAccountId.Value}' was not found.");

        if (!account.IsActive)
            throw new DomainValidationException("financial_account_inactive", $"Financial account '{account.Name}' is inactive.");

        if (!FinancialAccountType.TransferableTypes.Contains(account.AccountType))
        {
            throw new DomainValidationException(
                "invalid_payment_account_type",
                $"Control account type '{account.AccountType}' cannot be used directly as a payment account.");
        }

        if (account.BranchId.HasValue && branchId.HasValue && account.BranchId.Value != branchId.Value)
        {
            throw new DomainValidationException(
                "payment_account_branch_mismatch",
                $"Financial account '{account.Name}' belongs to a different branch.");
        }

        if (!string.IsNullOrWhiteSpace(paymentMode))
        {
            var mode = paymentMode.Trim();
            bool? modeOk = mode switch
            {
                _ when string.Equals(mode, PaymentMode.Cash, StringComparison.OrdinalIgnoreCase)
                    => account.AccountType == FinancialAccountType.ShopCash,
                _ when string.Equals(mode, PaymentMode.UPI, StringComparison.OrdinalIgnoreCase)
                    => account.AccountType is FinancialAccountType.Upi or FinancialAccountType.Bank or FinancialAccountType.PendingVerificationClearing,
                _ when string.Equals(mode, PaymentMode.DebitCard, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mode, PaymentMode.CreditCard, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mode, PaymentMode.Card, StringComparison.OrdinalIgnoreCase)
                    => account.AccountType is FinancialAccountType.CardClearing or FinancialAccountType.Bank or FinancialAccountType.PendingVerificationClearing,
                _ when string.Equals(mode, ExpensePaymentMode.BankTransfer, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mode, ExpensePaymentMode.Cheque, StringComparison.OrdinalIgnoreCase)
                    => account.AccountType == FinancialAccountType.Bank,
                _ => null
            };

            if (modeOk is null)
            {
                throw new DomainValidationException(
                    "invalid_payment_mode",
                    $"Payment mode '{mode}' cannot be used with a financial payment account.");
            }

            if (!modeOk.Value)
            {
                throw new DomainValidationException(
                    "payment_account_mode_mismatch",
                    $"Financial account '{account.Name}' ({account.AccountType}) is incompatible with payment mode '{mode}'.");
            }
        }

        return account;
    }

    public static async Task<IReadOnlyList<FinancialAccountDto>> BuildAccountDtosAsync(
        IReportingDbContext db,
        Guid tenantId,
        IReadOnlyList<FinancialAccount> accounts,
        CancellationToken ct)
    {
        if (accounts.Count == 0)
            return Array.Empty<FinancialAccountDto>();

        var accountIds = accounts.Select(a => a.Id).ToList();
        var branchIds = accounts.Where(a => a.BranchId.HasValue).Select(a => a.BranchId!.Value).Distinct().ToList();
        var userIds = accounts.Where(a => a.OwnerUserId.HasValue).Select(a => a.OwnerUserId!.Value).Distinct().ToList();

        var branchNames = branchIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<Branch>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(b => b.TenantId == tenantId && branchIds.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        var userNames = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<User>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(u => u.TenantId == tenantId && userIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        var ledgerSums = await db.Set<FinancialAccountLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId && accountIds.Contains(e.AccountId))
            .GroupBy(e => e.AccountId)
            .Select(g => new { AccountId = g.Key, Balance = g.Sum(x => x.Debit - x.Credit) })
            .ToDictionaryAsync(x => x.AccountId, x => x.Balance, ct);

        Dictionary<Guid, decimal>? workerBalances = null;
        if (accounts.Any(a => a.AccountType == FinancialAccountType.WorkerCash))
        {
            workerBalances = await db.Set<WorkerCashLedgerEntry>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(e => e.TenantId == tenantId)
                .GroupBy(e => e.WorkerUserId)
                .Select(g => new { WorkerUserId = g.Key, Balance = g.Sum(x => x.Debit - x.Credit) })
                .ToDictionaryAsync(x => x.WorkerUserId, x => x.Balance, ct);
        }

        decimal? supplierPayablesBalance = null;
        if (accounts.Any(a => a.AccountType == FinancialAccountType.SupplierPayables))
        {
            var supSums = await db.Set<SupplierLedgerEntry>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(e => e.TenantId == tenantId)
                .GroupBy(e => 1)
                .Select(g => new { Credit = g.Sum(x => x.Credit), Debit = g.Sum(x => x.Debit) })
                .FirstOrDefaultAsync(ct);
            supplierPayablesBalance = supSums is null ? 0m : supSums.Credit - supSums.Debit;
        }

        decimal? savingsLiabilityBalance = null;
        if (accounts.Any(a => a.AccountType == FinancialAccountType.CustomerSavingsLiability))
        {
            var savSums = await db.Set<CustomerSavingsLedgerEntry>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(e => e.TenantId == tenantId)
                .GroupBy(e => 1)
                .Select(g => new { Credit = g.Sum(x => x.Credit), Debit = g.Sum(x => x.Debit) })
                .FirstOrDefaultAsync(ct);
            savingsLiabilityBalance = savSums is null ? 0m : savSums.Credit - savSums.Debit;
        }

        return accounts.Select(a =>
        {
            decimal balance;
            string source;
            if (a.AccountType == FinancialAccountType.WorkerCash)
            {
                balance = a.OwnerUserId.HasValue && workerBalances is not null && workerBalances.TryGetValue(a.OwnerUserId.Value, out var wb)
                    ? wb
                    : 0m;
                source = BalanceSourceWorkerCashLedger;
            }
            else if (a.AccountType == FinancialAccountType.SupplierPayables)
            {
                balance = supplierPayablesBalance ?? 0m;
                source = BalanceSourceSupplierLedger;
            }
            else if (a.AccountType == FinancialAccountType.CustomerSavingsLiability)
            {
                balance = savingsLiabilityBalance ?? 0m;
                source = BalanceSourceSavingsLedger;
            }
            else
            {
                balance = ledgerSums.TryGetValue(a.Id, out var lb) ? lb : 0m;
                source = BalanceSourceAccountLedger;
            }

            return new FinancialAccountDto(
                a.Id,
                a.Code,
                a.Name,
                a.AccountType,
                a.BranchId,
                a.BranchId.HasValue && branchNames.TryGetValue(a.BranchId.Value, out var bn) ? bn : null,
                a.OwnerUserId,
                a.OwnerUserId.HasValue && userNames.TryGetValue(a.OwnerUserId.Value, out var un) ? un : null,
                a.BankName,
                a.AccountNumberLast4,
                a.UpiVpa,
                a.IsSystem,
                a.IsActive,
                balance,
                source,
                a.CreatedAt,
                a.UpdatedAt,
                a.RowVersion);
        }).ToList();
    }

    public static async Task<IReadOnlyList<InternalTransferDto>> MapTransferDtosAsync(
        IReportingDbContext db,
        Guid tenantId,
        IReadOnlyList<InternalTransfer> transfers,
        CancellationToken ct)
    {
        if (transfers.Count == 0)
            return Array.Empty<InternalTransferDto>();

        var accountIds = transfers.SelectMany(t => new[] { t.FromAccountId, t.ToAccountId }).Distinct().ToList();
        var branchIds = transfers
            .SelectMany(t => new[] { t.FromBranchId, t.ToBranchId })
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();
        var transferIds = transfers.Select(t => t.Id).ToList();

        var accounts = await db.Set<FinancialAccount>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId && accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, ct);

        var branches = branchIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<Branch>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(b => b.TenantId == tenantId && branchIds.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        var reversals = await db.Set<InternalTransfer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId && t.ReversalOfTransferId.HasValue && transferIds.Contains(t.ReversalOfTransferId.Value))
            .Select(t => new { OriginalId = t.ReversalOfTransferId!.Value, ReversalId = t.Id })
            .ToDictionaryAsync(x => x.OriginalId, x => x.ReversalId, ct);

        return transfers.Select(t =>
        {
            accounts.TryGetValue(t.FromAccountId, out var fromAcct);
            accounts.TryGetValue(t.ToAccountId, out var toAcct);
            return new InternalTransferDto(
                t.Id,
                t.TransferNumber,
                t.FromAccountId,
                fromAcct?.Code ?? string.Empty,
                fromAcct?.Name ?? string.Empty,
                fromAcct?.AccountType ?? string.Empty,
                t.FromBranchId,
                t.FromBranchId.HasValue && branches.TryGetValue(t.FromBranchId.Value, out var fbn) ? fbn : null,
                t.ToAccountId,
                toAcct?.Code ?? string.Empty,
                toAcct?.Name ?? string.Empty,
                toAcct?.AccountType ?? string.Empty,
                t.ToBranchId,
                t.ToBranchId.HasValue && branches.TryGetValue(t.ToBranchId.Value, out var tbn) ? tbn : null,
                t.Amount,
                t.TransferDate,
                t.Reference,
                t.Notes,
                t.ReversalOfTransferId.HasValue,
                t.ReversalOfTransferId,
                reversals.TryGetValue(t.Id, out var revId) ? revId : null,
                t.ReversalReason,
                t.RecordedByUserId,
                t.DeviceId,
                t.OperationId,
                t.CreatedAt);
        }).ToList();
    }

    public static DailyCashSessionDto MapSessionDto(DailyCashSession session, string branchName)
        => new(
            session.Id,
            session.BranchId,
            branchName,
            session.BusinessDate,
            session.Status,
            session.OpeningCash,
            session.OpeningNotes,
            session.OpenedByUserId,
            session.OpenedByDeviceId,
            session.OpenedAt,
            session.ExpectedClosingCash,
            session.CountedClosingCash,
            session.DiscrepancyAmount,
            session.DiscrepancyReason,
            session.SubmittedByUserId,
            session.SubmittedByDeviceId,
            session.SubmittedAt,
            session.ApprovedByUserId,
            session.ApprovedByDeviceId,
            session.ApprovedAt,
            session.ApprovalNotes,
            session.ClosedAt,
            session.ReopenCount,
            session.LastReopenedByUserId,
            session.LastReopenedAt,
            session.LastReopenReason,
            session.RowVersion);

    public static string GenerateTransferNumber(DateOnly date, Guid id)
        => $"ITR-{date:yyyyMMdd}-{id.ToString("N")[..8].ToUpperInvariant()}";

    public static (DateTimeOffset StartUtc, DateTimeOffset EndUtc) ResolveBusinessDayUtcBounds(
        DateOnly date,
        string timezoneId = "Asia/Kolkata")
    {
        TimeZoneInfo tz;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById(timezoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            if (string.Equals(timezoneId, "Asia/Kolkata", StringComparison.OrdinalIgnoreCase))
                tz = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
            else
                throw;
        }

        var startLocal = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var startUtc = new DateTimeOffset(startLocal, tz.GetUtcOffset(startLocal)).ToUniversalTime();

        var endLocal = date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var endUtc = new DateTimeOffset(endLocal, tz.GetUtcOffset(endLocal)).ToUniversalTime();

        return (startUtc, endUtc);
    }

    public static bool IsUniqueViolation(DbUpdateException ex, string? constraintName = null)
    {
        var current = ex.InnerException;
        while (current is not null)
        {
            if (current.GetType().Name == "PostgresException")
            {
                var sqlState = current.GetType().GetProperty("SqlState")?.GetValue(current) as string;
                var constraint = current.GetType().GetProperty("ConstraintName")?.GetValue(current) as string;
                if (sqlState == "23505" && (constraintName is null || string.Equals(constraint, constraintName, StringComparison.Ordinal)))
                    return true;
            }
            current = current.InnerException;
        }
        return false;
    }
}
