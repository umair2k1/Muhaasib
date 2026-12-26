using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Cash;
using Muhaasib.Application.Customers.AccountPayments;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Customers.Udhaari;

internal static class CustomerUdhaariPostingService
{
    public const string ApprovalEntityType = "CustomerUdhaari";
    public const string StatusPosted = "POSTED";
    public const string StatusPendingApproval = "PENDING_APPROVAL";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static string NormalizeCashGivenPaymentMode(string? rawMode)
    {
        if (string.IsNullOrWhiteSpace(rawMode))
        {
            throw new DomainValidationException(
                "udhaari_payment_mode_required",
                "Payment mode is required when udhaari type is CashGiven.");
        }

        var trimmed = rawMode.Trim();
        if (string.Equals(trimmed, PaymentMode.Cash, StringComparison.OrdinalIgnoreCase)) return PaymentMode.Cash;
        if (string.Equals(trimmed, PaymentMode.UPI, StringComparison.OrdinalIgnoreCase)) return PaymentMode.UPI;
        if (string.Equals(trimmed, PaymentMode.DebitCard, StringComparison.OrdinalIgnoreCase)) return PaymentMode.DebitCard;
        if (string.Equals(trimmed, PaymentMode.CreditCard, StringComparison.OrdinalIgnoreCase)) return PaymentMode.CreditCard;
        if (string.Equals(trimmed, PaymentMode.Card, StringComparison.OrdinalIgnoreCase)) return PaymentMode.Card;
        if (string.Equals(trimmed, ExpensePaymentMode.BankTransfer, StringComparison.OrdinalIgnoreCase)) return ExpensePaymentMode.BankTransfer;
        if (string.Equals(trimmed, ExpensePaymentMode.Cheque, StringComparison.OrdinalIgnoreCase)) return ExpensePaymentMode.Cheque;

        throw new DomainValidationException(
            "invalid_payment_mode",
            $"Payment mode '{trimmed}' is not valid for CashGiven udhaari. Allowed: Cash, UPI, DebitCard, CreditCard, Card, BankTransfer, Cheque.");
    }

    public static bool IsStandaloneUdhaariApproval(ApprovalRequest approval)
        => string.Equals(approval.OperationType, ApprovalOperationTypes.ManualUdhaariThreshold, StringComparison.Ordinal)
           || (string.Equals(approval.OperationType, ApprovalOperationTypes.CreditLimitBreach, StringComparison.Ordinal)
               && string.Equals(approval.EntityType, ApprovalEntityType, StringComparison.OrdinalIgnoreCase));

    public static async Task<List<DuplicatePhoneMatchDto>> FindDuplicatePhoneMatchesAsync(
        IAppDbContext db,
        Guid tenantId,
        string? rawPhone,
        CancellationToken ct)
    {
        var normalized = CustomerPhoneNormalizer.Normalize(rawPhone);
        if (normalized is null)
            return new List<DuplicatePhoneMatchDto>();

        var candidates = await db.Set<Customer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.Phone != null && c.Phone != "")
            .Select(c => new { c.Id, c.Name, c.Phone, c.Address })
            .ToListAsync(ct);

        var matched = candidates
            .Where(c => string.Equals(CustomerPhoneNormalizer.Normalize(c.Phone), normalized, StringComparison.Ordinal))
            .ToList();

        if (matched.Count == 0)
            return new List<DuplicatePhoneMatchDto>();

        var matchedIds = matched.Select(m => m.Id).ToList();
        var balances = await db.Set<CustomerLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId && matchedIds.Contains(e.CustomerId))
            .GroupBy(e => e.CustomerId)
            .Select(g => new { CustomerId = g.Key, Net = g.Sum(e => e.Debit - e.Credit) })
            .ToDictionaryAsync(x => x.CustomerId, x => Math.Max(0m, x.Net), ct);

        return matched
            .Select(m => new DuplicatePhoneMatchDto(
                m.Id,
                m.Name,
                m.Phone,
                m.Address,
                balances.GetValueOrDefault(m.Id, 0m)))
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static void ValidateNewCustomerInput(NewCustomerUdhaariInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
            throw new DomainValidationException("customer_name_required", "Customer name is required.");
        if (Customer.ContainsInvalidCharacters(input.Name))
            throw new DomainValidationException("invalid_customer_name", "Customer name contains invalid characters.");
        if (input.Phone is not null && Customer.ContainsInvalidCharacters(input.Phone))
            throw new DomainValidationException("invalid_customer_phone", "Customer phone contains invalid characters.");
        if (input.Gstin is not null && Customer.ContainsInvalidCharacters(input.Gstin))
            throw new DomainValidationException("invalid_customer_gstin", "Customer GSTIN contains invalid characters.");
        if (input.CreditLimit.HasValue)
        {
            if (input.CreditLimit.Value < 0m)
                throw new DomainValidationException("invalid_credit_limit", "Credit limit cannot be negative.");
            if (input.CreditLimit.Value > CustomerUdhaari.MaxAmount || decimal.Round(input.CreditLimit.Value, 2) != input.CreditLimit.Value)
                throw new DomainValidationException("invalid_credit_limit", $"Credit limit must be between 0.00 and {CustomerUdhaari.MaxAmount:F2} with at most 2 decimal places.");
        }

        // Reuse Customer domain normalization so invalid address/labels/breach-mode fail before approval creation.
        _ = Customer.NormalizeAddress(input.Address);
        _ = Customer.NormalizeLabels(input.Labels);
        _ = CreditLimitBreachMode.NormalizeOptional(input.CreditLimitBreachMode);
    }

    public static async Task EnsureNoUnconfirmedDuplicatePhoneAsync(
        IAppDbContext db,
        Guid tenantId,
        string? rawPhone,
        bool confirmDuplicatePhone,
        CancellationToken ct)
    {
        if (confirmDuplicatePhone)
            return;

        var matches = await FindDuplicatePhoneMatchesAsync(db, tenantId, rawPhone, ct);
        if (matches.Count > 0)
        {
            var first = matches[0];
            throw new DomainValidationException(
                "duplicate_customer_phone",
                $"A customer with phone number '{first.Phone}' already exists ({first.Name}). Select the existing customer or explicitly confirm duplicate phone.",
                new Dictionary<string, object?>
                {
                    ["matches"] = matches
                });
        }
    }

    public static async Task<CreateCustomerUdhaariResult> CreateOrRequestApprovalAsync(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        ICustomerLedgerService ledgerService,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext,
        IOperationContext? operationContext,
        CreateCustomerUdhaariCommand request,
        CancellationToken ct)
    {
        CustomerPaymentAllocationHelper.ValidateAttribution(clientContext);

        var hasExisting = request.CustomerId.HasValue;
        var hasNew = request.NewCustomer is not null;
        if (hasExisting == hasNew)
        {
            throw new DomainValidationException(
                "udhaari_customer_target_invalid",
                "Specify either CustomerId or NewCustomer, not both or neither.");
        }

        if (request.CustomerId == Guid.Empty)
        {
            throw new DomainValidationException("invalid_customer_id", "Customer ID cannot be empty.");
        }

        var branchId = request.BranchId ?? branchContext.CurrentBranchId
            ?? throw new DomainValidationException("branch_context_required", "A branch is required to create standalone udhaari.");

        var branch = await CashHelper.LoadTenantBranchOrThrowAsync(
            db, scope.TenantId, branchId, requireActive: true, requireCashBalance: false, ct);
        CustomerPaymentAllocationHelper.EnsureBranchAccessible(
            scope, branch.Id, "You do not have access to create udhaari for the specified branch.");

        var udhaariType = CustomerUdhaariType.Normalize(request.UdhaariType);
        var amount = request.Amount;
        CustomerUdhaari.ValidateAmount(amount);

        var today = clock.BusinessDate;
        var now = clock.UtcNow;
        var entryDate = request.EntryDate ?? today;
        if (entryDate == default || entryDate > today)
        {
            throw new DomainValidationException(
                "invalid_udhaari_date",
                $"Entry date must be on or before the current business date ({today:yyyy-MM-dd}).");
        }

        if (request.DueDate.HasValue && request.DueDate.Value < entryDate)
        {
            throw new DomainValidationException(
                "invalid_udhaari_due_date",
                "Due date cannot be earlier than the entry date.");
        }

        var normalizedNotes = CustomerUdhaari.NormalizeRequiredText(
            request.Notes, CustomerUdhaari.MaxNotesLength,
            "udhaari_notes_required", "invalid_udhaari_notes", "Notes / reason");
        var normalizedRef = CustomerUdhaari.NormalizeOptionalText(
            request.Reference, CustomerUdhaari.MaxReferenceLength,
            "invalid_udhaari_reference", "Reference");

        string? paymentMode = null;
        FinancialAccount? paymentAccount = null;
        if (udhaariType == CustomerUdhaariType.CashGiven)
        {
            paymentMode = NormalizeCashGivenPaymentMode(request.PaymentMode);
            if (!request.PaymentAccountId.HasValue || request.PaymentAccountId.Value == Guid.Empty)
            {
                throw new DomainValidationException(
                    "udhaari_payment_account_required",
                    "A valid payment account is required when udhaari type is CashGiven.");
            }

            paymentAccount = await CashHelper.ValidateOptionalPaymentAccountAsync(
                db, scope.TenantId, request.PaymentAccountId.Value, paymentMode, branch.Id, ct);
            await DailyCashCloseGuard.EnsureDayOpenAsync(db, scope.TenantId, branch.Id, entryDate, ct);
        }
        else
        {
            if (request.PaymentAccountId.HasValue)
            {
                throw new DomainValidationException(
                    "udhaari_payment_account_forbidden",
                    "UnitemizedCredit udhaari must not specify a payment account.");
            }
            if (!string.IsNullOrWhiteSpace(request.PaymentMode))
            {
                throw new DomainValidationException(
                    "udhaari_payment_mode_forbidden",
                    "UnitemizedCredit udhaari must not specify a payment mode.");
            }
        }

        var access = await UserAccessLoader.LoadAsync(db, scope.UserId, scope.TenantId, ct);
        var hasLiveRoles = access.AllBranches || access.Permissions.Count > 0;
        var isOwner = hasLiveRoles ? access.IsOwner : scope.IsOwner;
        var canManageSettings = isOwner || (hasLiveRoles
            ? access.Permissions.Contains(PermissionCatalog.SettingsManage)
            : scope.HasPermission(PermissionCatalog.SettingsManage));

        Customer? existingCustomer = null;
        decimal existingBalance = 0m;
        decimal? creditLimit = null;
        string? customerBreachOverride = null;
        string customerDisplayName;

        if (hasExisting)
        {
            existingCustomer = await CustomerPaymentAllocationHelper.LoadCustomerOrThrowAsync(
                db, scope, request.CustomerId!.Value, ct);
            existingBalance = await ledgerService.GetConsolidatedBalanceAsync(existingCustomer.Id, ct);
            creditLimit = existingCustomer.CreditLimit;
            customerBreachOverride = existingCustomer.CreditLimitBreachMode;
            customerDisplayName = existingCustomer.Name;
        }
        else
        {
            ValidateNewCustomerInput(request.NewCustomer!);
            var setsCreditPolicy = request.NewCustomer!.CreditLimit.HasValue
                || !string.IsNullOrWhiteSpace(request.NewCustomer.CreditLimitBreachMode);
            if (setsCreditPolicy && !canManageSettings)
            {
                throw new DomainException(
                    "forbidden",
                    $"Missing required permission '{PermissionCatalog.SettingsManage}' to set customer credit limit or breach mode.");
            }
            await EnsureNoUnconfirmedDuplicatePhoneAsync(
                db, scope.TenantId, request.NewCustomer.Phone, request.ConfirmDuplicatePhone, ct);
            creditLimit = request.NewCustomer.CreditLimit;
            customerBreachOverride = CreditLimitBreachMode.NormalizeOptional(request.NewCustomer.CreditLimitBreachMode);
            customerDisplayName = request.NewCustomer.Name.Trim();
        }

        var projectedBalance = Money.Round2(existingBalance + amount);
        var creditLimitBreached = creditLimit.HasValue && projectedBalance > creditLimit.Value;
        CreditLimitWarningDto? creditLimitWarning = null;
        bool creditLimitRequiresApproval = false;
        bool creditLimitOwnerOverride = false;
        string? effectiveBreachMode = null;

        if (creditLimitBreached)
        {
            var globalDefault = await CreditLimitPolicySupport.LoadDefaultModeAsync(db, scope.TenantId, ct);
            effectiveBreachMode = CreditLimitBreachMode.ResolveEffective(customerBreachOverride, globalDefault);
            var alreadyOver = existingBalance > creditLimit!.Value;
            var deviation = Money.Round2(projectedBalance - creditLimit.Value);
            var alreadyOverClause = alreadyOver ? $" (already over limit at {existingBalance:F2})" : string.Empty;

            if (effectiveBreachMode == CreditLimitBreachMode.HardBlock)
            {
                throw new DomainValidationException(
                    "credit_limit_hard_blocked",
                    $"Standalone udhaari blocked (HARD_BLOCK): this entry would bring the customer's balance to {projectedBalance:F2}{alreadyOverClause}, exceeding their credit limit of {creditLimit.Value:F2} by {deviation:F2}.");
            }

            if (effectiveBreachMode == CreditLimitBreachMode.WarnOnly)
            {
                creditLimitWarning = new CreditLimitWarningDto(
                    BreachMode: effectiveBreachMode,
                    CreditLimit: creditLimit.Value,
                    ExistingBalance: existingBalance,
                    NewCreditAmount: amount,
                    ProjectedBalance: projectedBalance,
                    Deviation: deviation,
                    AlreadyOverLimit: alreadyOver,
                    Message: $"Credit limit warning (WARN_ONLY): this udhaari would bring the customer's balance to {projectedBalance:F2}{alreadyOverClause}, exceeding their credit limit of {creditLimit.Value:F2} by {deviation:F2}.");
            }
            else if (isOwner)
            {
                creditLimitOwnerOverride = true;
            }
            else
            {
                creditLimitRequiresApproval = true;
            }
        }

        decimal? effectiveThreshold = null;
        bool thresholdExceeded = false;
        if (!isOwner)
        {
            effectiveThreshold = await ApprovalThresholdHelper.ResolveEffectiveThresholdAsync(
                db, scope.TenantId, ApprovalOperationTypes.ManualUdhaariThreshold, scope.UserId, ct);
            thresholdExceeded = effectiveThreshold.HasValue && amount > effectiveThreshold.Value;
        }

        var deviceId = RequestAttribution.ResolveDeviceId(scope, clientContext);
        var normalizedIdem = RequestAttribution.Normalize(request.IdempotencyKey);
        var operationId = RequestAttribution.Normalize(
            RequestAttribution.ResolveOperationId(operationContext, clientContext) ?? request.IdempotencyKey);

        // If approval is required, do NOT write Customer, CustomerUdhaari, CustomerLedgerEntry, or Cash rows.
        if (creditLimitRequiresApproval || thresholdExceeded)
        {
            if (string.IsNullOrWhiteSpace(deviceId))
            {
                throw new DomainValidationException(
                    "device_id_required",
                    "A non-empty device identifier is required to submit a standalone udhaari approval request.");
            }

            var opType = creditLimitRequiresApproval
                ? ApprovalOperationTypes.CreditLimitBreach
                : ApprovalOperationTypes.ManualUdhaariThreshold;

            var reasonParts = new List<string>();
            if (creditLimitRequiresApproval)
                reasonParts.Add($"credit limit breached ({projectedBalance:F2} > {creditLimit!.Value:F2})");
            if (thresholdExceeded)
                reasonParts.Add($"exceeds udhaari threshold ({amount:F2} > {effectiveThreshold!.Value:F2})");

            var reasonPrefix = $"Standalone {udhaariType} udhaari of {amount:F2} for " +
                $"{(hasNew ? $"new customer '{customerDisplayName}'" : $"'{customerDisplayName}'")} " +
                $"({string.Join(" and ", reasonParts)}). Notes: ";
            const int maxReasonLength = 500;
            var reason = reasonPrefix.Length >= maxReasonLength
                ? reasonPrefix[..maxReasonLength]
                : (reasonPrefix + normalizedNotes).Length <= maxReasonLength
                    ? reasonPrefix + normalizedNotes
                    : (reasonPrefix + normalizedNotes)[..(maxReasonLength - 3)] + "...";

            var payload = new ManualUdhaariApprovalPayload(
                ExistingCustomerId: existingCustomer?.Id,
                CustomerName: customerDisplayName,
                NewCustomer: hasNew ? request.NewCustomer : null,
                ConfirmDuplicatePhone: request.ConfirmDuplicatePhone,
                BranchId: branch.Id,
                BranchName: branch.Name,
                UdhaariType: udhaariType,
                Amount: amount,
                EntryDate: entryDate,
                DueDate: request.DueDate,
                Notes: normalizedNotes,
                Reference: normalizedRef,
                PaymentMode: paymentMode,
                PaymentAccountId: paymentAccount?.Id,
                PaymentAccountName: paymentAccount?.Name,
                CreditLimitBreached: creditLimitRequiresApproval,
                CreditLimit: creditLimit,
                ExistingBalance: existingBalance,
                ProjectedBalance: projectedBalance,
                ThresholdExceeded: thresholdExceeded,
                EffectiveThreshold: effectiveThreshold,
                RequesterOperationId: operationId,
                RequesterIdempotencyKey: normalizedIdem);

            var approval = ApprovalRequest.Create(
                tenantId: scope.TenantId,
                branchId: branch.Id,
                operationType: opType,
                entityType: ApprovalEntityType,
                entityId: existingCustomer?.Id.ToString() ?? "NEW_CUSTOMER",
                requesterUserId: scope.UserId,
                requesterDeviceId: deviceId,
                requestedAt: now,
                requestedValue: amount,
                baselineValue: thresholdExceeded ? effectiveThreshold : creditLimit,
                requestReason: reason,
                metadataJson: JsonSerializer.Serialize(payload, JsonOptions));

            await db.Set<ApprovalRequest>().AddAsync(approval, ct);
            await audit.WriteAsync(
                branch.Id,
                "customer.udhaari_approval_requested",
                "ApprovalRequest",
                approval.Id.ToString(),
                new
                {
                    approval.OperationType,
                    approval.EntityType,
                    approval.EntityId,
                    branchId = branch.Id,
                    udhaariType,
                    amount,
                    hasNewCustomer = hasNew,
                    creditLimitRequiresApproval,
                    thresholdExceeded
                },
                ct);

            await db.SaveChangesAsync(ct);

            return new CreateCustomerUdhaariResult(
                Status: StatusPendingApproval,
                Udhaari: null,
                ApprovalRequestId: approval.Id,
                ApprovalOperationType: approval.OperationType,
                CreditLimitWarning: creditLimitWarning,
                Message: "Owner approval required before this udhaari is posted. Submitted to the Approvals Inbox.");
        }

        // Direct atomic posting (no approval required, or owner direct override).
        var customer = existingCustomer ?? CreateCustomerEntity(scope.TenantId, request.NewCustomer!, now);
        if (existingCustomer is null)
        {
            await db.Set<Customer>().AddAsync(customer, ct);
        }

        var udhaari = CustomerUdhaari.Create(
            tenantId: scope.TenantId,
            branchId: branch.Id,
            customerId: customer.Id,
            udhaariType: udhaariType,
            amount: amount,
            entryDate: entryDate,
            dueDate: request.DueDate,
            notes: normalizedNotes,
            reference: normalizedRef,
            paymentMode: paymentMode,
            paymentAccountId: paymentAccount?.Id,
            createdBy: scope.UserId,
            createdAt: now,
            approvalRequestId: null,
            creditLimitApprovalOverride: creditLimitOwnerOverride,
            deviceId: deviceId,
            operationId: operationId,
            idempotencyKey: normalizedIdem);

        await PersistPostedUdhaariAsync(
            db, scope.TenantId, ledgerService, audit, udhaari, customer,
            createdNewCustomer: existingCustomer is null,
            creditLimitWarning, creditLimitOwnerOverride, approvalRequest: null,
            actorUserId: scope.UserId, deviceId: deviceId, operationId: operationId, now: now, ct: ct);

        await db.SaveChangesAsync(ct);

        var dto = await LoadSingleDtoAsync(db, scope.TenantId, udhaari.Id, ct);
        return new CreateCustomerUdhaariResult(
            Status: StatusPosted,
            Udhaari: dto,
            ApprovalRequestId: null,
            ApprovalOperationType: null,
            CreditLimitWarning: creditLimitWarning,
            Message: creditLimitWarning?.Message);
    }

    public static async Task ExecuteApprovedAsync(
        IAppDbContext db,
        ApprovalRequest approval,
        Guid approverUserId,
        string approverDeviceId,
        DateTimeOffset decidedAt,
        IAuditWriter audit,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(approval.MetadataJson))
        {
            throw new DomainValidationException(
                "invalid_approval_record",
                "Standalone udhaari approval request is missing its execution payload.");
        }

        ManualUdhaariApprovalPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<ManualUdhaariApprovalPayload>(approval.MetadataJson, JsonOptions);
        }
        catch (JsonException)
        {
            throw new DomainValidationException(
                "invalid_approval_record",
                "Standalone udhaari approval payload JSON is malformed.");
        }

        if (payload is null)
        {
            throw new DomainValidationException(
                "invalid_approval_record",
                "Standalone udhaari approval payload cannot be empty.");
        }

        var alreadyExecuted = await db.Set<CustomerUdhaari>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(u => u.TenantId == approval.TenantId && u.ApprovalRequestId == approval.Id, ct);
        if (alreadyExecuted)
        {
            throw new DomainValidationException(
                "udhaari_approval_already_used",
                "This standalone udhaari approval request has already been executed.");
        }

        var branch = await CashHelper.LoadTenantBranchOrThrowAsync(
            db, approval.TenantId, payload.BranchId, requireActive: true, requireCashBalance: false, ct);

        if (!approval.BranchId.HasValue || approval.BranchId.Value != branch.Id)
        {
            throw new DomainValidationException(
                "invalid_approval_record",
                "Approval request branch does not match the standalone udhaari payload branch.");
        }
        if (approval.RequestedValue != payload.Amount)
        {
            throw new DomainValidationException(
                "invalid_approval_record",
                "Approval request amount does not match the standalone udhaari payload amount.");
        }

        var udhaariType = CustomerUdhaariType.Normalize(payload.UdhaariType);
        if (udhaariType == CustomerUdhaariType.CashGiven)
        {
            await CashHelper.ValidateOptionalPaymentAccountAsync(
                db, approval.TenantId, payload.PaymentAccountId, payload.PaymentMode, branch.Id, ct);
            await DailyCashCloseGuard.EnsureDayOpenAsync(db, approval.TenantId, branch.Id, payload.EntryDate, ct);
        }

        Customer customer;
        bool createdNewCustomer = false;
        if (payload.ExistingCustomerId.HasValue)
        {
            customer = await db.Set<Customer>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.TenantId == approval.TenantId && c.Id == payload.ExistingCustomerId.Value, ct)
                ?? throw new DomainValidationException("customer_not_found", $"Customer '{payload.ExistingCustomerId.Value}' was not found.");

            // Re-check HARD_BLOCK in case an owner switched the customer's breach mode while pending.
            if (customer.CreditLimit.HasValue)
            {
                var currentSums = await db.Set<CustomerLedgerEntry>()
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(e => e.TenantId == approval.TenantId && e.CustomerId == customer.Id)
                    .GroupBy(e => 1)
                    .Select(g => new { Debit = g.Sum(e => e.Debit), Credit = g.Sum(e => e.Credit) })
                    .FirstOrDefaultAsync(ct);
                var currentBalance = currentSums is null ? 0m : Math.Max(0m, currentSums.Debit - currentSums.Credit);
                var projected = Money.Round2(currentBalance + payload.Amount);
                if (projected > customer.CreditLimit.Value)
                {
                    var globalDefault = await CreditLimitPolicySupport.LoadDefaultModeAsync(db, approval.TenantId, ct);
                    var mode = CreditLimitBreachMode.ResolveEffective(customer.CreditLimitBreachMode, globalDefault);
                    if (mode == CreditLimitBreachMode.HardBlock)
                    {
                        throw new DomainValidationException(
                            "credit_limit_hard_blocked",
                            $"Cannot execute approval: customer is now set to HARD_BLOCK and balance {projected:F2} exceeds limit {customer.CreditLimit.Value:F2}.");
                    }
                }
            }
        }
        else if (payload.NewCustomer is not null)
        {
            ValidateNewCustomerInput(payload.NewCustomer);
            await EnsureNoUnconfirmedDuplicatePhoneAsync(
                db, approval.TenantId, payload.NewCustomer.Phone, payload.ConfirmDuplicatePhone, ct);
            customer = CreateCustomerEntity(approval.TenantId, payload.NewCustomer, decidedAt);

            // Re-check HARD_BLOCK in case an owner switched the global breach mode while pending.
            if (customer.CreditLimit.HasValue && payload.Amount > customer.CreditLimit.Value)
            {
                var globalDefault = await CreditLimitPolicySupport.LoadDefaultModeAsync(db, approval.TenantId, ct);
                var mode = CreditLimitBreachMode.ResolveEffective(customer.CreditLimitBreachMode, globalDefault);
                if (mode == CreditLimitBreachMode.HardBlock)
                {
                    throw new DomainValidationException(
                        "credit_limit_hard_blocked",
                        $"Cannot execute approval: effective credit-limit policy is now HARD_BLOCK and amount {payload.Amount:F2} exceeds limit {customer.CreditLimit.Value:F2}.");
                }
            }

            await db.Set<Customer>().AddAsync(customer, ct);
            createdNewCustomer = true;
        }
        else
        {
            throw new DomainValidationException(
                "invalid_approval_record",
                "Standalone udhaari approval payload must contain either ExistingCustomerId or NewCustomer.");
        }

        var udhaari = CustomerUdhaari.Create(
            tenantId: approval.TenantId,
            branchId: branch.Id,
            customerId: customer.Id,
            udhaariType: udhaariType,
            amount: payload.Amount,
            entryDate: payload.EntryDate,
            dueDate: payload.DueDate,
            notes: payload.Notes,
            reference: payload.Reference,
            paymentMode: payload.PaymentMode,
            paymentAccountId: payload.PaymentAccountId,
            createdBy: approval.RequesterUserId,
            createdAt: decidedAt,
            approvalRequestId: approval.Id,
            creditLimitApprovalOverride: false,
            deviceId: approval.RequesterDeviceId,
            operationId: payload.RequesterOperationId,
            idempotencyKey: payload.RequesterIdempotencyKey);

        await db.Set<CustomerUdhaari>().AddAsync(udhaari, ct);

        var ledgerEntry = CustomerLedgerEntry.CreateDebit(
            approval.TenantId, customer.Id, null,
            CustomerLedgerEntryType.ManualUdhaari,
            udhaari.Amount, udhaari.BranchId, udhaari.EntryDate, udhaari.Id.ToString(),
            decidedAt, udhaari.Id);
        await db.Set<CustomerLedgerEntry>().AddAsync(ledgerEntry, ct);

        if (udhaari.UdhaariType == CustomerUdhaariType.CashGiven)
        {
            await CashHelper.RecordPaymentAccountEntryAsync(
                db, approval.TenantId, udhaari.PaymentAccountId, udhaari.BranchId,
                isInflow: false, udhaari.Amount, udhaari.EntryDate,
                "CustomerUdhaari", udhaari.Id.ToString(), udhaari.Notes,
                approval.RequesterUserId, approval.RequesterDeviceId, udhaari.OperationId, decidedAt, ct);
        }

        await audit.WriteAsync(
            branch.Id,
            "customer.udhaari_created",
            "CustomerUdhaari",
            udhaari.Id.ToString(),
            new
            {
                udhaari.UdhaariNumber,
                udhaari.CustomerId,
                customerName = customer.Name,
                createdNewCustomer,
                udhaari.BranchId,
                udhaari.UdhaariType,
                udhaari.Amount,
                udhaari.EntryDate,
                udhaari.DueDate,
                udhaari.PaymentMode,
                udhaari.PaymentAccountId,
                approvalRequestId = approval.Id,
                approval.OperationType,
                approval.RequesterUserId,
                approval.RequesterDeviceId,
                approverUserId,
                approverDeviceId
            },
            ct);
    }

    private static Customer CreateCustomerEntity(Guid tenantId, NewCustomerUdhaariInput input, DateTimeOffset now)
    {
        var customer = Customer.Create(
            tenantId,
            input.Name,
            input.Phone?.Trim(),
            input.Gstin?.Trim(),
            createdAt: now,
            address: input.Address,
            labels: input.Labels,
            creditLimitBreachMode: input.CreditLimitBreachMode);
        if (input.CreditLimit.HasValue)
        {
            customer.SetCreditLimit(input.CreditLimit.Value);
        }
        return customer;
    }

    private static async Task PersistPostedUdhaariAsync(
        IAppDbContext db,
        Guid tenantId,
        ICustomerLedgerService ledgerService,
        IAuditWriter audit,
        CustomerUdhaari udhaari,
        Customer customer,
        bool createdNewCustomer,
        CreditLimitWarningDto? creditLimitWarning,
        bool creditLimitOwnerOverride,
        ApprovalRequest? approvalRequest,
        Guid actorUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        await db.Set<CustomerUdhaari>().AddAsync(udhaari, ct);

        await ledgerService.RecordManualUdhaariDebitAsync(
            customer.Id, udhaari.Id, udhaari.Amount, udhaari.BranchId, udhaari.EntryDate, now, ct);

        if (udhaari.UdhaariType == CustomerUdhaariType.CashGiven)
        {
            await CashHelper.RecordPaymentAccountEntryAsync(
                db, tenantId, udhaari.PaymentAccountId, udhaari.BranchId,
                isInflow: false, udhaari.Amount, udhaari.EntryDate,
                "CustomerUdhaari", udhaari.Id.ToString(), udhaari.Notes,
                actorUserId, deviceId, operationId, now, ct);
        }

        await audit.WriteAsync(
            udhaari.BranchId,
            "customer.udhaari_created",
            "CustomerUdhaari",
            udhaari.Id.ToString(),
            new
            {
                udhaari.UdhaariNumber,
                udhaari.CustomerId,
                customerName = customer.Name,
                createdNewCustomer,
                udhaari.BranchId,
                udhaari.UdhaariType,
                udhaari.Amount,
                udhaari.EntryDate,
                udhaari.DueDate,
                udhaari.PaymentMode,
                udhaari.PaymentAccountId,
                approvalRequestId = approvalRequest?.Id,
                creditLimitOwnerOverride
            },
            ct);

        if (creditLimitWarning is not null)
        {
            await audit.WriteAsync(
                udhaari.BranchId,
                "customer.udhaari_credit_limit_warned",
                "Customer",
                customer.Id.ToString(),
                new
                {
                    udhaariId = udhaari.Id,
                    udhaari.UdhaariNumber,
                    creditLimitWarning.BreachMode,
                    creditLimitWarning.CreditLimit,
                    creditLimitWarning.ExistingBalance,
                    creditLimitWarning.NewCreditAmount,
                    creditLimitWarning.ProjectedBalance,
                    creditLimitWarning.Deviation
                },
                ct);
        }
        else if (creditLimitOwnerOverride)
        {
            await audit.WriteAsync(
                udhaari.BranchId,
                "customer.udhaari_credit_limit_overridden",
                "Customer",
                customer.Id.ToString(),
                new
                {
                    udhaariId = udhaari.Id,
                    udhaari.UdhaariNumber,
                    amount = udhaari.Amount,
                    approverUserId = actorUserId
                },
                ct);
        }
    }

    public static async Task<Dictionary<Guid, decimal>> GetAllocatedTotalsByUdhaariIdsAsync(
        IAppDbContext db,
        Guid tenantId,
        IReadOnlyCollection<Guid> udhaariIds,
        CancellationToken ct)
    {
        if (udhaariIds.Count == 0)
            return new Dictionary<Guid, decimal>();

        var gross = await db.Set<CustomerPaymentAllocation>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.CustomerUdhaariId != null && udhaariIds.Contains(a.CustomerUdhaariId.Value))
            .GroupBy(a => a.CustomerUdhaariId!.Value)
            .Select(g => new { UdhaariId = g.Key, Total = g.Sum(a => a.Amount) })
            .ToDictionaryAsync(x => x.UdhaariId, x => x.Total, ct);

        var reversed = await db.Set<CustomerPaymentAllocationReversal>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.CustomerUdhaariId != null && udhaariIds.Contains(r.CustomerUdhaariId.Value))
            .GroupBy(r => r.CustomerUdhaariId!.Value)
            .Select(g => new { UdhaariId = g.Key, Total = g.Sum(r => r.Amount) })
            .ToDictionaryAsync(x => x.UdhaariId, x => x.Total, ct);

        return gross.ToDictionary(
            kv => kv.Key,
            kv => Math.Max(0m, kv.Value - reversed.GetValueOrDefault(kv.Key, 0m)));
    }

    public static async Task<IReadOnlyList<CustomerUdhaariDto>> MapDtosAsync(
        IAppDbContext db,
        Guid tenantId,
        IReadOnlyList<CustomerUdhaari> entries,
        CancellationToken ct)
    {
        if (entries.Count == 0)
            return Array.Empty<CustomerUdhaariDto>();

        var udhaariIds = entries.Select(e => e.Id).ToList();
        var customerIds = entries.Select(e => e.CustomerId).Distinct().ToList();
        var branchIds = entries.Select(e => e.BranchId).Distinct().ToList();

        var reversals = await db.Set<CustomerUdhaariReversal>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId && udhaariIds.Contains(r.CustomerUdhaariId))
            .ToDictionaryAsync(r => r.CustomerUdhaariId, ct);

        var allocatedMap = await GetAllocatedTotalsByUdhaariIdsAsync(db, tenantId, udhaariIds, ct);

        var accountIds = entries
            .Select(e => e.PaymentAccountId)
            .Concat(reversals.Values.Select(r => r.PaymentAccountId))
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var userIds = entries
            .Select(e => e.CreatedBy)
            .Concat(reversals.Values.Select(r => r.ReversedBy))
            .Distinct()
            .ToList();

        var customerNames = await db.Set<Customer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var branchNames = await db.Set<Branch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId && branchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        var accountNames = accountIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<FinancialAccount>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.TenantId == tenantId && accountIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Name, ct);

        var userNames = await db.Set<User>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId && userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        return entries.Select(e =>
        {
            var reversal = reversals.GetValueOrDefault(e.Id);
            var allocated = allocatedMap.GetValueOrDefault(e.Id, 0m);
            var outstanding = reversal is not null ? 0m : Math.Max(0m, e.Amount - allocated);
            var branchName = branchNames.GetValueOrDefault(e.BranchId, string.Empty);

            CustomerUdhaariReversalDto? revDto = reversal is null
                ? null
                : new CustomerUdhaariReversalDto(
                    reversal.Id,
                    reversal.CustomerUdhaariId,
                    reversal.CustomerId,
                    reversal.BranchId,
                    branchName,
                    reversal.Amount,
                    reversal.ReversalDate,
                    reversal.Reason,
                    reversal.PaymentAccountId,
                    reversal.PaymentAccountId.HasValue ? accountNames.GetValueOrDefault(reversal.PaymentAccountId.Value) : null,
                    reversal.ReversedBy,
                    userNames.GetValueOrDefault(reversal.ReversedBy, string.Empty),
                    reversal.ReversedAt,
                    reversal.DeviceId,
                    reversal.OperationId);

            return new CustomerUdhaariDto(
                e.Id,
                e.CustomerId,
                customerNames.GetValueOrDefault(e.CustomerId, string.Empty),
                e.BranchId,
                branchName,
                e.UdhaariNumber,
                e.UdhaariType,
                e.Amount,
                allocated,
                outstanding,
                e.EntryDate,
                e.DueDate,
                e.Notes,
                e.Reference,
                e.PaymentMode,
                e.PaymentAccountId,
                e.PaymentAccountId.HasValue ? accountNames.GetValueOrDefault(e.PaymentAccountId.Value) : null,
                e.ApprovalRequestId,
                e.CreditLimitApprovalOverride,
                reversal is not null,
                revDto,
                e.CreatedBy,
                userNames.GetValueOrDefault(e.CreatedBy, string.Empty),
                e.CreatedAt,
                e.DeviceId,
                e.OperationId);
        }).ToList();
    }

    public static async Task<CustomerUdhaariDto> LoadSingleDtoAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid udhaariId,
        CancellationToken ct)
    {
        var entity = await db.Set<CustomerUdhaari>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstAsync(u => u.TenantId == tenantId && u.Id == udhaariId, ct);

        return (await MapDtosAsync(db, tenantId, new[] { entity }, ct))[0];
    }
}
