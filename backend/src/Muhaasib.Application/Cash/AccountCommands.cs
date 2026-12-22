using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Cash;

public record CreateFinancialAccountCommand(
    string Code,
    string Name,
    string AccountType,
    Guid? BranchId = null,
    Guid? OwnerUserId = null,
    string? BankName = null,
    string? AccountNumberLast4 = null,
    string? UpiVpa = null)
    : IRequest<FinancialAccountDto>, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "cash.accounts.create";
    public bool IdempotencyRequired => true;
}

public class CreateFinancialAccountValidator : AbstractValidator<CreateFinancialAccountCommand>
{
    public CreateFinancialAccountValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(CashLimits.MaxCodeLength);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(CashLimits.MaxNameLength);
        RuleFor(x => x.AccountType).NotEmpty().Must(FinancialAccountType.IsValid)
            .WithMessage("Invalid financial account type.");
        RuleFor(x => x.BankName).MaximumLength(CashLimits.MaxBankNameLength).When(x => x.BankName is not null);
        RuleFor(x => x.AccountNumberLast4).MaximumLength(CashLimits.MaxLast4Length).When(x => x.AccountNumberLast4 is not null);
        RuleFor(x => x.UpiVpa).MaximumLength(CashLimits.MaxUpiVpaLength).When(x => x.UpiVpa is not null);
    }
}

public class CreateFinancialAccountHandler : IRequestHandler<CreateFinancialAccountCommand, FinancialAccountDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;

    public CreateFinancialAccountHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
    }

    public async Task<FinancialAccountDto> Handle(CreateFinancialAccountCommand request, CancellationToken ct)
    {
        CashHelper.EnsureOnlineOnly(_clientContext, "Creating a financial account");
        var deviceId = CashHelper.RequireDeviceId(_scope, _clientContext);
        var normalizedType = FinancialAccountType.ValidateOrThrow(request.AccountType);
        var normalizedCode = FinancialAccount.NormalizeCode(request.Code);

        if (CashHelper.IsReservedSystemCode(normalizedCode))
        {
            throw new DomainValidationException(
                "reserved_financial_account_code",
                $"Account code '{normalizedCode}' is reserved for system accounts.");
        }

        var codeExists = await _db.Set<FinancialAccount>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(a => a.TenantId == _scope.TenantId && a.Code == normalizedCode, ct);
        if (codeExists)
        {
            throw new DomainValidationException(
                "financial_account_code_taken",
                $"Financial account code '{normalizedCode}' is already in use.");
        }

        if (request.BranchId.HasValue)
        {
            await CashHelper.LoadTenantBranchOrThrowAsync(
                _db,
                _scope.TenantId,
                request.BranchId.Value,
                requireActive: true,
                requireCashBalance: normalizedType == FinancialAccountType.ShopCash,
                ct);
        }

        if (normalizedType == FinancialAccountType.ShopCash)
        {
            var shopCashExists = await _db.Set<FinancialAccount>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(a => a.TenantId == _scope.TenantId
                    && a.AccountType == FinancialAccountType.ShopCash
                    && a.BranchId == request.BranchId, ct);
            if (shopCashExists)
            {
                throw new DomainValidationException(
                    "shop_cash_account_exists",
                    "This branch already has a ShopCash account.");
            }
        }

        if (normalizedType == FinancialAccountType.WorkerCash)
        {
            if (!request.OwnerUserId.HasValue || request.OwnerUserId.Value == Guid.Empty)
            {
                throw new DomainValidationException(
                    "invalid_worker_user_id",
                    "WorkerCash accounts require a worker user ID.");
            }

            var workerExists = await _db.Set<User>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(u => u.TenantId == _scope.TenantId && u.Id == request.OwnerUserId.Value, ct);
            if (!workerExists)
                throw new DomainValidationException("user_not_found", $"User '{request.OwnerUserId.Value}' was not found.");

            var workerCashExists = await _db.Set<FinancialAccount>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(a => a.TenantId == _scope.TenantId
                    && a.AccountType == FinancialAccountType.WorkerCash
                    && a.OwnerUserId == request.OwnerUserId.Value, ct);
            if (workerCashExists)
            {
                throw new DomainValidationException(
                    "worker_cash_account_exists",
                    "This worker already has a WorkerCash account.");
            }
        }

        var now = _clock.UtcNow;
        var account = FinancialAccount.Create(
            _scope.TenantId,
            normalizedCode,
            request.Name,
            normalizedType,
            _scope.UserId,
            now,
            request.BranchId,
            request.OwnerUserId,
            request.BankName,
            request.AccountNumberLast4,
            request.UpiVpa,
            isSystem: false,
            deviceId: deviceId);

        await _db.Set<FinancialAccount>().AddAsync(account, ct);

        await _audit.WriteAsync(
            account.BranchId,
            "cash.account_created",
            "FinancialAccount",
            account.Id.ToString(),
            new { account.Code, account.Name, account.AccountType, account.BranchId, account.OwnerUserId },
            ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (CashHelper.IsUniqueViolation(ex))
        {
            throw new DomainValidationException(
                "financial_account_code_taken",
                "A financial account with this code or unique scope already exists.");
        }

        var dtos = await CashHelper.BuildAccountDtosAsync(_db, _scope.TenantId, new[] { account }, ct);
        return dtos[0];
    }
}

public record UpdateFinancialAccountCommand(
    Guid AccountId,
    string Name,
    string? BankName = null,
    string? AccountNumberLast4 = null,
    string? UpiVpa = null,
    uint? ExpectedRowVersion = null)
    : IRequest<FinancialAccountDto>, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
}

public class UpdateFinancialAccountValidator : AbstractValidator<UpdateFinancialAccountCommand>
{
    public UpdateFinancialAccountValidator()
    {
        RuleFor(x => x.AccountId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(CashLimits.MaxNameLength);
        RuleFor(x => x.BankName).MaximumLength(CashLimits.MaxBankNameLength).When(x => x.BankName is not null);
        RuleFor(x => x.AccountNumberLast4).MaximumLength(CashLimits.MaxLast4Length).When(x => x.AccountNumberLast4 is not null);
        RuleFor(x => x.UpiVpa).MaximumLength(CashLimits.MaxUpiVpaLength).When(x => x.UpiVpa is not null);
    }
}

public class UpdateFinancialAccountHandler : IRequestHandler<UpdateFinancialAccountCommand, FinancialAccountDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;

    public UpdateFinancialAccountHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
    }

    public async Task<FinancialAccountDto> Handle(UpdateFinancialAccountCommand request, CancellationToken ct)
    {
        CashHelper.EnsureOnlineOnly(_clientContext, "Updating a financial account");
        _ = CashHelper.RequireDeviceId(_scope, _clientContext);

        var account = await _db.Set<FinancialAccount>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == request.AccountId, ct)
            ?? throw new DomainValidationException("financial_account_not_found", $"Financial account '{request.AccountId}' was not found.");

        if (request.ExpectedRowVersion.HasValue && account.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainValidationException("financial_account_stale_state", "Financial account was modified concurrently. Reload and retry.");

        account.UpdateProfile(request.Name, request.BankName, request.AccountNumberLast4, request.UpiVpa, _clock.UtcNow);

        await _audit.WriteAsync(
            account.BranchId,
            "cash.account_updated",
            "FinancialAccount",
            account.Id.ToString(),
            new { account.Name, account.BankName, account.AccountNumberLast4, account.UpiVpa },
            ct);

        await _db.SaveChangesAsync(ct);

        var dtos = await CashHelper.BuildAccountDtosAsync(_db, _scope.TenantId, new[] { account }, ct);
        return dtos[0];
    }
}

public record SetFinancialAccountActiveCommand(
    Guid AccountId,
    bool IsActive,
    uint? ExpectedRowVersion = null)
    : IRequest<FinancialAccountDto>, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
}

public class SetFinancialAccountActiveHandler : IRequestHandler<SetFinancialAccountActiveCommand, FinancialAccountDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;

    public SetFinancialAccountActiveHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
    }

    public async Task<FinancialAccountDto> Handle(SetFinancialAccountActiveCommand request, CancellationToken ct)
    {
        CashHelper.EnsureOnlineOnly(_clientContext, "Changing financial account status");
        _ = CashHelper.RequireDeviceId(_scope, _clientContext);

        var account = await _db.Set<FinancialAccount>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == request.AccountId, ct)
            ?? throw new DomainValidationException("financial_account_not_found", $"Financial account '{request.AccountId}' was not found.");

        if (request.ExpectedRowVersion.HasValue && account.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainValidationException("financial_account_stale_state", "Financial account was modified concurrently. Reload and retry.");

        if (request.IsActive) account.Activate(_clock.UtcNow);
        else account.Deactivate(_clock.UtcNow);

        await _audit.WriteAsync(
            account.BranchId,
            request.IsActive ? "cash.account_activated" : "cash.account_deactivated",
            "FinancialAccount",
            account.Id.ToString(),
            new { account.Code, account.IsActive },
            ct);

        await _db.SaveChangesAsync(ct);

        var dtos = await CashHelper.BuildAccountDtosAsync(_db, _scope.TenantId, new[] { account }, ct);
        return dtos[0];
    }
}

public record EnsureDefaultFinancialAccountsCommand()
    : IRequest<IReadOnlyList<FinancialAccountDto>>, IRequiresOwner, IOnlineOnlyOperation, ISerializableRequest;

public class EnsureDefaultFinancialAccountsHandler
    : IRequestHandler<EnsureDefaultFinancialAccountsCommand, IReadOnlyList<FinancialAccountDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;

    public EnsureDefaultFinancialAccountsHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _clientContext = clientContext;
    }

    public async Task<IReadOnlyList<FinancialAccountDto>> Handle(
        EnsureDefaultFinancialAccountsCommand request,
        CancellationToken ct)
    {
        CashHelper.EnsureOnlineOnly(_clientContext, "Provisioning default financial accounts");
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);

        await CashHelper.EnsureSystemControlAccountsAsync(_db, _scope.TenantId, _scope.UserId, _clock.UtcNow, deviceId, ct);
        await _db.SaveChangesAsync(ct);

        var accounts = await _db.Set<FinancialAccount>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == _scope.TenantId)
            .OrderBy(a => a.AccountType)
            .ThenBy(a => a.Code)
            .ToListAsync(ct);

        return await CashHelper.BuildAccountDtosAsync(_db, _scope.TenantId, accounts, ct);
    }
}
