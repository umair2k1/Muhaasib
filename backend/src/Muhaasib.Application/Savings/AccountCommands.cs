using System.Text.Json;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Savings;

public record EnrollSavingsCustomerCommand(Guid CustomerId)
    : IRequest<CustomerSavingsAccountDto>, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "savings.enroll";
    public bool IdempotencyRequired { get; init; } = false;
}

public class EnrollSavingsCustomerValidator : AbstractValidator<EnrollSavingsCustomerCommand>
{
    public EnrollSavingsCustomerValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
    }
}

public class EnrollSavingsCustomerHandler : IRequestHandler<EnrollSavingsCustomerCommand, CustomerSavingsAccountDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IAuditWriter _audit;

    public EnrollSavingsCustomerHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _clientContext = clientContext;
        _audit = audit;
    }

    public async Task<CustomerSavingsAccountDto> Handle(EnrollSavingsCustomerCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var deviceId = SavingsHelper.RequireDeviceId(_scope, _clientContext);
        await SavingsHelper.LoadCustomerOrThrowAsync(_db, _scope.TenantId, request.CustomerId, ct);

        var now = _clock.UtcNow;
        var account = await _db.Set<CustomerSavingsAccount>()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.CustomerId == request.CustomerId, ct);

        var action = "savings.enrolled";
        if (account is null)
        {
            account = CustomerSavingsAccount.Create(_scope.TenantId, request.CustomerId, _scope.UserId, deviceId, now);
            await _db.Set<CustomerSavingsAccount>().AddAsync(account, ct);
        }
        else if (!account.IsActive)
        {
            var isOwner = await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct);
            if (!isOwner)
                throw new DomainException("forbidden", "Only an owner can reopen a closed savings account.");
            account.Reopen(now);
            action = "savings.account_reopened";
        }

        await _audit.WriteAsync(
            branchId: null,
            action: action,
            entityType: "CustomerSavingsAccount",
            entityId: account.Id.ToString(),
            changes: new { account.CustomerId, account.Status, deviceId },
            ct: ct);

        await _db.SaveChangesAsync(ct);
        return await SavingsHelper.MapAccountDtoAsync(_db, _scope.TenantId, account, ct);
    }
}

public record CloseSavingsAccountCommand(Guid CustomerId, string? Reason = null)
    : IRequest<CustomerSavingsAccountDto>, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "savings.close";
    public bool IdempotencyRequired { get; init; } = false;
}

public class CloseSavingsAccountHandler : IRequestHandler<CloseSavingsAccountCommand, CustomerSavingsAccountDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IAuditWriter _audit;

    public CloseSavingsAccountHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _clientContext = clientContext;
        _audit = audit;
    }

    public async Task<CustomerSavingsAccountDto> Handle(CloseSavingsAccountCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        SavingsHelper.EnsureOnlineOnly(_clientContext, "Closing a savings account");
        var isOwner = await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct);
        if (!isOwner)
            throw new DomainException("forbidden", "Only an owner can close a customer savings account.");

        var deviceId = SavingsHelper.RequireDeviceId(_scope, _clientContext);
        var account = await _db.Set<CustomerSavingsAccount>()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.CustomerId == request.CustomerId, ct)
            ?? throw new DomainValidationException("savings_account_not_found", $"Savings account for customer '{request.CustomerId}' was not found.");

        var breakdown = await SavingsHelper.ComputeBreakdownAsync(_db, _scope.TenantId, account.Id, ct);
        if (breakdown.Balance > 0m)
        {
            throw new DomainValidationException(
                "savings_account_has_balance",
                $"Cannot close savings account with remaining balance of {breakdown.Balance:F2}. Redeem, withdraw, transfer, or settle it first.");
        }

        account.Close(_clock.UtcNow);
        await _audit.WriteAsync(
            branchId: null,
            action: "savings.account_closed",
            entityType: "CustomerSavingsAccount",
            entityId: account.Id.ToString(),
            changes: new { account.CustomerId, request.Reason, deviceId },
            ct: ct);

        await _db.SaveChangesAsync(ct);
        return await SavingsHelper.MapAccountDtoAsync(_db, _scope.TenantId, account, ct);
    }
}

public record UpdateSavingsSettingsCommand(decimal BenefitDiscountPercent, bool AllowDiscountStacking)
    : IRequest<SavingsSchemePolicyDto>, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "savings.policy.update";
    public bool IdempotencyRequired { get; init; } = false;
}

public class UpdateSavingsSettingsValidator : AbstractValidator<UpdateSavingsSettingsCommand>
{
    public UpdateSavingsSettingsValidator()
    {
        RuleFor(x => x.BenefitDiscountPercent)
            .InclusiveBetween(0m, 100m)
            .Must(v => decimal.Round(v, 2) == v)
            .WithMessage("BenefitDiscountPercent must be between 0 and 100 with at most 2 decimal places.");
    }
}

public class UpdateSavingsSettingsHandler : IRequestHandler<UpdateSavingsSettingsCommand, SavingsSchemePolicyDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly IAuditWriter _audit;

    public UpdateSavingsSettingsHandler(
        IAppDbContext db,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clientContext = clientContext;
        _audit = audit;
    }

    public async Task<SavingsSchemePolicyDto> Handle(UpdateSavingsSettingsCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        SavingsHelper.EnsureOnlineOnly(_clientContext, "Updating savings scheme policy");
        var isOwner = await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct);
        if (!isOwner)
            throw new DomainException("forbidden", "Only an owner can update savings scheme policy settings.");

        var policy = new SavingsSchemePolicyDto(Money.Round2(request.BenefitDiscountPercent), request.AllowDiscountStacking);
        var json = JsonSerializer.Serialize(policy, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        await _db.ExecuteRawSqlAsync(@"
            INSERT INTO settings (tenant_id, branch_id, key, value)
            VALUES ({0}, NULL, {1}, {2}::jsonb)
            ON CONFLICT (tenant_id, branch_id_key, key)
            DO UPDATE SET value = EXCLUDED.value",
            new object[] { _scope.TenantId, SavingsLimits.SettingsKey, json },
            ct);

        await _audit.WriteAsync(
            branchId: null,
            action: "savings.policy_updated",
            entityType: "Setting",
            entityId: SavingsLimits.SettingsKey,
            changes: policy,
            ct: ct);

        await _db.SaveChangesAsync(ct);
        return policy;
    }
}

public record SetSavingsSpecialPriceCommand(Guid ProductId, Guid? ProductVariantId, decimal? SpecialPrice)
    : IRequest<SavingsSpecialPriceResult>, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "savings.special-price.set";
    public bool IdempotencyRequired { get; init; } = false;
}

public class SetSavingsSpecialPriceValidator : AbstractValidator<SetSavingsSpecialPriceCommand>
{
    public SetSavingsSpecialPriceValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty();
        RuleFor(x => x.SpecialPrice)
            .InclusiveBetween(0m, 9999999999999999.99m)
            .Must(v => decimal.Round(v!.Value, 2) == v.Value)
            .When(x => x.SpecialPrice.HasValue)
            .WithMessage("SpecialPrice must be non-negative with at most 2 decimal places.");
    }
}

public class SetSavingsSpecialPriceHandler : IRequestHandler<SetSavingsSpecialPriceCommand, SavingsSpecialPriceResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly IAuditWriter _audit;

    public SetSavingsSpecialPriceHandler(
        IAppDbContext db,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clientContext = clientContext;
        _audit = audit;
    }

    public async Task<SavingsSpecialPriceResult> Handle(SetSavingsSpecialPriceCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        SavingsHelper.EnsureOnlineOnly(_clientContext, "Updating savings special price");
        var isOwner = await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct);
        if (!isOwner)
            throw new DomainException("forbidden", "Only an owner can configure savings scheme special prices.");

        var product = await _db.Set<Product>()
            .FirstOrDefaultAsync(p => p.TenantId == _scope.TenantId && p.Id == request.ProductId, ct)
            ?? throw new DomainValidationException("product_not_found", $"Product '{request.ProductId}' was not found.");

        decimal? previousPrice;
        if (request.ProductVariantId.HasValue)
        {
            var variant = await _db.Set<ProductVariant>()
                .FirstOrDefaultAsync(v => v.TenantId == _scope.TenantId && v.ProductId == product.Id && v.Id == request.ProductVariantId.Value, ct)
                ?? throw new DomainValidationException("variant_not_found", $"Variant '{request.ProductVariantId.Value}' was not found.");
            previousPrice = variant.SavingsSpecialPrice;
            variant.SetSavingsSpecialPrice(request.SpecialPrice);
        }
        else
        {
            previousPrice = product.SavingsSpecialPrice;
            product.SetSavingsSpecialPrice(request.SpecialPrice);
        }

        await _audit.WriteAsync(
            branchId: null,
            action: "savings.special_price_updated",
            entityType: request.ProductVariantId.HasValue ? "ProductVariant" : "Product",
            entityId: (request.ProductVariantId ?? request.ProductId).ToString(),
            changes: new
            {
                request.ProductId,
                request.ProductVariantId,
                PreviousSpecialPrice = previousPrice,
                NewSpecialPrice = request.SpecialPrice
            },
            ct: ct);

        await _db.SaveChangesAsync(ct);
        return new SavingsSpecialPriceResult(request.ProductId, request.ProductVariantId, request.SpecialPrice);
    }
}
