using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;

namespace Muhaasib.Application.Savings;

public record RecordSavingsGiftCommand(
    Guid CustomerId,
    string GiftType,
    string ItemDescription,
    decimal Quantity = 1m,
    decimal EstimatedValue = 0m,
    Guid? SaleId = null,
    string? OccasionName = null,
    Guid? ProductId = null,
    Guid? ProductVariantId = null,
    bool DeductStock = false,
    DateOnly? GivenDate = null,
    Guid? BranchId = null,
    string? Notes = null,
    string? Unit = null)
    : IRequest<SavingsGiftDto>, ISerializableRequest, IIdempotentRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "savings.gift";
    public bool IdempotencyRequired { get; init; } = true;
}

public class RecordSavingsGiftValidator : AbstractValidator<RecordSavingsGiftCommand>
{
    public RecordSavingsGiftValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.GiftType).NotEmpty().MaximumLength(32);
        RuleFor(x => x.ItemDescription).NotEmpty().MaximumLength(SavingsLimits.MaxItemDescriptionLength);
        RuleFor(x => x.Quantity).GreaterThan(0m)
            .Must(QuantityRules.HasValidScale)
            .WithMessage($"Quantity cannot have more than {QuantityRules.MaxScale} decimal places.");
        RuleFor(x => x.EstimatedValue).GreaterThanOrEqualTo(0m)
            .Must(v => decimal.Round(v, 2) == v)
            .WithMessage("EstimatedValue must be non-negative with at most 2 decimal places.");
        RuleFor(x => x.OccasionName).MaximumLength(SavingsLimits.MaxOccasionNameLength).When(x => x.OccasionName is not null);
        RuleFor(x => x.Notes).MaximumLength(SavingsLimits.MaxNotesLength).When(x => x.Notes is not null);
    }
}

public class RecordSavingsGiftHandler : IRequestHandler<RecordSavingsGiftCommand, SavingsGiftDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IOperationContext? _operationContext;
    private readonly IAuditWriter _audit;

    public RecordSavingsGiftHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IInventoryStockService stockService,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        IAuditWriter audit,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _stockService = stockService;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
        _audit = audit;
    }

    public async Task<SavingsGiftDto> Handle(RecordSavingsGiftCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var branchId = request.BranchId ?? _branchContext.CurrentBranchId
            ?? throw new DomainValidationException("branch_context_required", "Branch context is required to record a savings gift.");
        var deviceId = SavingsHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;

        var customer = await SavingsHelper.LoadCustomerOrThrowAsync(_db, _scope.TenantId, request.CustomerId, ct);
        var branch = await SavingsHelper.LoadBranchOrThrowAsync(
            _db, _scope.TenantId, branchId, requireActive: true, requireCashBalance: false, ct);

        var account = await _db.Set<CustomerSavingsAccount>()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.CustomerId == request.CustomerId, ct)
            ?? throw new DomainValidationException("savings_account_not_found", $"Customer '{request.CustomerId}' does not have a savings account.");

        if (request.SaleId.HasValue)
        {
            var sale = await _db.Set<Sale>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.TenantId == _scope.TenantId && s.Id == request.SaleId.Value, ct)
                ?? throw new DomainValidationException("sale_not_found", $"Sale '{request.SaleId.Value}' was not found.");
            if (sale.CustomerId != request.CustomerId)
                throw new DomainValidationException("invalid_savings_gift", "Linked sale does not belong to this customer.");
        }

        if (request.ProductId.HasValue)
        {
            var productExists = await _db.Set<Product>()
                .AsNoTracking()
                .AnyAsync(p => p.TenantId == _scope.TenantId && p.Id == request.ProductId.Value, ct);
            if (!productExists)
                throw new DomainValidationException("product_not_found", $"Product '{request.ProductId.Value}' was not found.");

            if (request.ProductVariantId.HasValue)
            {
                var variantExists = await _db.Set<ProductVariant>()
                    .AsNoTracking()
                    .AnyAsync(v => v.TenantId == _scope.TenantId && v.ProductId == request.ProductId.Value && v.Id == request.ProductVariantId.Value, ct);
                if (!variantExists)
                    throw new DomainValidationException("variant_not_found", $"Variant '{request.ProductVariantId.Value}' was not found.");
            }
        }

        var now = _clock.UtcNow;
        var givenDate = request.GivenDate ?? _clock.BusinessDate;

        var effectiveGiftQty = request.Quantity;
        if (request.ProductId.HasValue)
        {
            var convertedGift = await UomResolutionHelper.ConvertToBaseAsync(
                _db, _scope.TenantId, request.ProductId.Value, request.ProductVariantId,
                request.Quantity, request.Unit, allowZero: false, fieldName: "Gift quantity", ct: ct);
            effectiveGiftQty = convertedGift.BaseQty;
        }

        var gift = CustomerSavingsGift.Create(
            _scope.TenantId, account.Id, request.CustomerId, branchId,
            request.GiftType, request.SaleId, request.OccasionName,
            request.ProductId, request.ProductVariantId,
            request.ItemDescription, effectiveGiftQty, request.EstimatedValue,
            request.DeductStock, request.Notes, givenDate,
            _scope.UserId, deviceId, operationId, now);

        if (request.DeductStock)
        {
            var deduction = await _stockService.DeductStockOrClampAsync(
                branchId, request.ProductId!.Value, effectiveGiftQty,
                MovementType.GiftOut, "SavingsGift", gift.Id.ToString(), ct,
                request.ProductVariantId, allowProductLevelFallback: true);
            if (deduction.ShortageQty > 0m)
            {
                throw new DomainValidationException(
                    "insufficient_stock",
                    $"Insufficient stock to deduct {QuantityRules.Format(effectiveGiftQty)} unit(s) for savings gift (available: {QuantityRules.Format(deduction.AvailableQtyBefore)}).");
            }
        }

        await _db.Set<CustomerSavingsGift>().AddAsync(gift, ct);
        await _audit.WriteAsync(
            branchId,
            "savings.gift_recorded",
            "CustomerSavingsGift",
            gift.Id.ToString(),
            new
            {
                accountId = account.Id,
                customerId = request.CustomerId,
                gift.GiftType,
                gift.SaleId,
                gift.OccasionName,
                gift.ItemDescription,
                gift.Quantity,
                gift.EstimatedValue,
                gift.StockDeducted
            },
            ct);

        await _db.SaveChangesAsync(ct);

        var recorder = await _db.Set<Muhaasib.Domain.Identity.User>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId == _scope.TenantId && u.Id == _scope.UserId)
            .Select(u => u.DisplayName)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        return new SavingsGiftDto(
            gift.Id, gift.SavingsAccountId, gift.CustomerId, customer.Name,
            gift.BranchId, branch.Name, gift.GiftType, gift.SaleId,
            gift.OccasionName, gift.ProductId, gift.ProductVariantId,
            gift.ItemDescription, gift.Quantity, gift.EstimatedValue,
            gift.StockDeducted, gift.Notes, gift.GivenDate,
            gift.RecordedByUserId, recorder, gift.CreatedAt);
    }
}
