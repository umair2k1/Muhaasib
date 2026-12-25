using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tax;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Sales.DeliveryChallans;

public record DeliveryChallanLineInput(
    Guid? ProductId,
    Guid? ProductVariantId,
    string ItemName,
    string? HsnCode,
    decimal Qty,
    decimal UnitValue,
    string? Imei = null);

public record DeliveryChallanItemDto(
    Guid Id,
    Guid? ProductId,
    Guid? ProductVariantId,
    string ItemName,
    string? HsnSnapshot,
    decimal Qty,
    decimal UnitValue,
    decimal LineTotal,
    string? Imei);

public record DeliveryChallanSummaryDto(
    Guid Id,
    Guid BranchId,
    string ChallanNumber,
    DateOnly ChallanDate,
    string ChallanType,
    Guid? CustomerId,
    string RecipientName,
    decimal TotalQty,
    decimal DeclaredValue,
    string Status,
    Guid? ConvertedSaleId,
    DateTimeOffset CreatedAt);

public record DeliveryChallanDetailDto(
    Guid Id,
    Guid BranchId,
    string ChallanNumber,
    DateOnly ChallanDate,
    string ChallanType,
    Guid? CustomerId,
    string RecipientName,
    string? RecipientGstin,
    string? RecipientAddress,
    string? PlaceOfSupplyStateCode,
    string? VehicleNumber,
    string? TransporterName,
    string? Notes,
    decimal TotalQty,
    decimal DeclaredValue,
    string Status,
    Guid? ConvertedSaleId,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string? DeviceId,
    string? OperationId,
    IReadOnlyList<DeliveryChallanItemDto> Items);

public record CreateDeliveryChallanCommand(
    string ChallanType,
    Guid? CustomerId,
    string? RecipientName,
    string? RecipientGstin,
    string? RecipientAddress,
    string? PlaceOfSupplyStateCode,
    string? VehicleNumber,
    string? TransporterName,
    string? Notes,
    IReadOnlyList<DeliveryChallanLineInput> Lines)
    : IRequest<DeliveryChallanDetailDto>, IRequiresPermission, IReadCommittedWriteRequest, IIdempotentRequest
{
    public string RequiredPermission => "pos:checkout";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "sales.delivery_challan";
    public bool IdempotencyRequired => false;
}

public sealed class CreateDeliveryChallanValidator : AbstractValidator<CreateDeliveryChallanCommand>
{
    public CreateDeliveryChallanValidator()
    {
        RuleFor(x => x.ChallanType)
            .NotEmpty()
            .Must(t => DeliveryChallanType.All.Any(c => string.Equals(c, t?.Trim(), StringComparison.OrdinalIgnoreCase)))
            .WithMessage($"ChallanType must be one of: {string.Join(", ", DeliveryChallanType.All)}.");

        RuleFor(x => x.PlaceOfSupplyStateCode)
            .Matches(@"^(0[1-9]|[12][0-9]|3[0-8]|97|99)$")
            .When(x => !string.IsNullOrWhiteSpace(x.PlaceOfSupplyStateCode))
            .WithMessage("PlaceOfSupplyStateCode must be a valid 2-digit Indian GST state code (01-38, 97, or 99).");

        RuleFor(x => x)
            .Must(x => x.CustomerId.HasValue || !string.IsNullOrWhiteSpace(x.RecipientName))
            .WithMessage("Either CustomerId or RecipientName is required.");

        RuleFor(x => x.RecipientName)
            .MaximumLength(200)
            .Must(NoNul).WithMessage("RecipientName must not contain NUL characters.");
        RuleFor(x => x.RecipientGstin)
            .MaximumLength(20)
            .Must(NoNul).WithMessage("RecipientGstin must not contain NUL characters.");
        RuleFor(x => x.RecipientAddress)
            .MaximumLength(500)
            .Must(NoNul).WithMessage("RecipientAddress must not contain NUL characters.");
        RuleFor(x => x.VehicleNumber)
            .MaximumLength(32)
            .Must(NoNul).WithMessage("VehicleNumber must not contain NUL characters.");
        RuleFor(x => x.TransporterName)
            .MaximumLength(150)
            .Must(NoNul).WithMessage("TransporterName must not contain NUL characters.");
        RuleFor(x => x.Notes)
            .MaximumLength(1000)
            .Must(NoNul).WithMessage("Notes must not contain NUL characters.");

        RuleFor(x => x.Lines).NotEmpty().WithMessage("At least one line item is required.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ItemName).NotEmpty().When(l => !l.ProductId.HasValue);
            line.RuleFor(l => l.ItemName)
                .MaximumLength(200)
                .Must(NoNul).WithMessage("ItemName must not contain NUL characters.");
            line.RuleFor(l => l.HsnCode)
                .MaximumLength(32)
                .Must(NoNul).WithMessage("HsnCode must not contain NUL characters.");
            line.RuleFor(l => l.Imei)
                .MaximumLength(128)
                .Must(NoNul).WithMessage("Imei must not contain NUL characters.");
            line.RuleFor(l => l.Qty).GreaterThan(0);
            line.RuleFor(l => l.UnitValue).GreaterThanOrEqualTo(0);
        });
    }

    private static bool NoNul(string? value) => value is null || !value.Contains('\0');
}

public sealed class CreateDeliveryChallanHandler : IRequestHandler<CreateDeliveryChallanCommand, DeliveryChallanDetailDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInvoiceSequenceAllocator _sequenceAllocator;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public CreateDeliveryChallanHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IInvoiceSequenceAllocator sequenceAllocator,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _sequenceAllocator = sequenceAllocator;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<DeliveryChallanDetailDto> Handle(CreateDeliveryChallanCommand request, CancellationToken ct)
    {
        var branchId = _branchContext.CurrentBranchId
            ?? throw new DomainValidationException("branch_context_required", "Branch context is required.");
        var branch = await _db.Set<Branch>().AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == branchId && b.TenantId == _scope.TenantId, ct)
            ?? throw new DomainException("branch_not_found", "Branch not found.");

        var recipientName = request.RecipientName;
        var recipientGstin = request.RecipientGstin;
        var recipientAddress = request.RecipientAddress;
        if (request.CustomerId.HasValue)
        {
            var customer = await _db.Set<Customer>().AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == request.CustomerId.Value && c.TenantId == _scope.TenantId, ct)
                ?? throw new DomainValidationException("customer_not_found", $"Customer '{request.CustomerId.Value}' not found.");
            recipientName = string.IsNullOrWhiteSpace(recipientName) ? customer.Name : recipientName;
            recipientGstin ??= customer.Gstin;
            recipientAddress ??= customer.Address;
        }

        var (placeOfSupply, _) = GstSupplyContext.Resolve(branch.Gstin, recipientGstin, request.PlaceOfSupplyStateCode);
        var businessDate = _clock.BusinessDate;
        var now = _clock.UtcNow;
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey;

        var fyLabel = InvoiceNumberFormatter.FinancialYearLabel(businessDate);
        var seriesKey = InvoiceNumberFormatter.SeriesKeyFor(DocumentSeriesCodes.DeliveryChallan, fyLabel);
        var seq = await _sequenceAllocator.AllocateNextAsync(_scope.TenantId, branchId, seriesKey, ct);
        var challanNumber = InvoiceNumberFormatter.FormatDocumentNumber(
            branch.Code, DocumentSeriesCodes.DeliveryChallan, fyLabel, seq);

        var challan = DeliveryChallan.Create(
            _scope.TenantId,
            branchId,
            challanNumber,
            businessDate,
            request.ChallanType,
            request.CustomerId,
            recipientName!,
            recipientGstin,
            recipientAddress,
            placeOfSupply,
            request.VehicleNumber,
            request.TransporterName,
            request.Notes,
            _scope.UserId,
            now,
            deviceId,
            operationId);

        await _db.Set<DeliveryChallan>().AddAsync(challan, ct);

        foreach (var line in request.Lines)
        {
            Product? product = null;
            if (line.ProductId.HasValue)
            {
                product = await _db.Set<Product>().AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == line.ProductId.Value && p.TenantId == _scope.TenantId, ct)
                    ?? throw new DomainValidationException("product_not_found", $"Product '{line.ProductId.Value}' not found.");
            }

            var itemName = string.IsNullOrWhiteSpace(line.ItemName) ? product!.Name : line.ItemName;
            var hsn = string.IsNullOrWhiteSpace(line.HsnCode) ? product?.HsnCode : line.HsnCode;
            var item = DeliveryChallanItem.Create(
                _scope.TenantId,
                challan.Id,
                line.ProductId,
                line.ProductVariantId,
                itemName,
                hsn,
                line.Qty,
                line.UnitValue,
                line.Imei);
            challan.AddItem(item);
            await _db.Set<DeliveryChallanItem>().AddAsync(item, ct);
        }

        await _audit.WriteAsync(
            branchId,
            "delivery_challan.created",
            "DeliveryChallan",
            challan.Id.ToString(),
            new { challan.ChallanNumber, challan.ChallanType, challan.TotalQty, challan.DeclaredValue },
            ct);

        await _db.SaveChangesAsync(ct);
        return MapToDetailDto(challan);
    }

    internal static DeliveryChallanDetailDto MapToDetailDto(DeliveryChallan c) => new(
        c.Id,
        c.BranchId,
        c.ChallanNumber,
        c.ChallanDate,
        c.ChallanType,
        c.CustomerId,
        c.RecipientName,
        c.RecipientGstin,
        c.RecipientAddress,
        c.PlaceOfSupplyStateCode,
        c.VehicleNumber,
        c.TransporterName,
        c.Notes,
        c.TotalQty,
        c.DeclaredValue,
        c.Status,
        c.ConvertedSaleId,
        c.CreatedBy,
        c.CreatedAt,
        c.DeviceId,
        c.OperationId,
        c.Items.Select(i => new DeliveryChallanItemDto(
            i.Id, i.ProductId, i.ProductVariantId, i.ItemName, i.HsnSnapshot, i.Qty, i.UnitValue, i.LineTotal, i.Imei)).ToList());
}

public record CancelDeliveryChallanCommand(Guid ChallanId, string? Reason = null)
    : IRequest<DeliveryChallanDetailDto>, IRequiresPermission, IReadCommittedWriteRequest, IIdempotentRequest
{
    public string RequiredPermission => "pos:checkout";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"sales.delivery_challan.cancel:{ChallanId}";
    public bool IdempotencyRequired => false;
}

public sealed class CancelDeliveryChallanHandler : IRequestHandler<CancelDeliveryChallanCommand, DeliveryChallanDetailDto>
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IBranchContext? _branchContext;

    public CancelDeliveryChallanHandler(IAppDbContext db, IAuditWriter audit, IBranchContext? branchContext = null)
    {
        _db = db;
        _audit = audit;
        _branchContext = branchContext;
    }

    public async Task<DeliveryChallanDetailDto> Handle(CancelDeliveryChallanCommand request, CancellationToken ct)
    {
        var challan = await _db.Set<DeliveryChallan>()
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.Id == request.ChallanId, ct)
            ?? throw new DomainValidationException("delivery_challan_not_found", $"Delivery challan '{request.ChallanId}' was not found.");

        if (_branchContext is { HasBranchContext: true, CurrentBranchId: not null }
            && challan.BranchId != _branchContext.CurrentBranchId.Value)
        {
            throw new DomainException("forbidden", "Delivery challan belongs to a different branch than the active branch context.");
        }

        challan.Cancel(request.Reason);

        await _audit.WriteAsync(
            challan.BranchId,
            "delivery_challan.cancelled",
            "DeliveryChallan",
            challan.Id.ToString(),
            new { challan.ChallanNumber, request.Reason },
            ct);

        await _db.SaveChangesAsync(ct);
        return CreateDeliveryChallanHandler.MapToDetailDto(challan);
    }
}

public record GetDeliveryChallansQuery(
    Guid? BranchId = null,
    string? Status = null,
    string? ChallanType = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<DeliveryChallanSummaryDto>>, IReportingRequest, IRequiresAnyPermission
{
    public IReadOnlyList<string> RequiredAnyPermissions => Muhaasib.Application.Sales.CreditNotes.GetCreditNotesQuery.SalesReadPermissions;
}

public sealed class GetDeliveryChallansHandler : IRequestHandler<GetDeliveryChallansQuery, PagedResult<DeliveryChallanSummaryDto>>
{
    private readonly IReportingDbContext _db;

    public GetDeliveryChallansHandler(IReportingDbContext db) => _db = db;

    public async Task<PagedResult<DeliveryChallanSummaryDto>> Handle(GetDeliveryChallansQuery request, CancellationToken ct)
    {
        var query = _db.Set<DeliveryChallan>().AsNoTracking();
        if (request.BranchId.HasValue) query = query.Where(c => c.BranchId == request.BranchId.Value);
        if (!string.IsNullOrWhiteSpace(request.Status)) query = query.Where(c => c.Status == request.Status);
        if (!string.IsNullOrWhiteSpace(request.ChallanType)) query = query.Where(c => c.ChallanType == request.ChallanType);
        if (request.FromDate.HasValue) query = query.Where(c => c.ChallanDate >= request.FromDate.Value);
        if (request.ToDate.HasValue) query = query.Where(c => c.ChallanDate <= request.ToDate.Value);

        var total = await query.CountAsync(ct);
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 200);

        var items = await query
            .OrderByDescending(c => c.ChallanDate)
            .ThenByDescending(c => c.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new DeliveryChallanSummaryDto(
                c.Id, c.BranchId, c.ChallanNumber, c.ChallanDate, c.ChallanType,
                c.CustomerId, c.RecipientName, c.TotalQty, c.DeclaredValue,
                c.Status, c.ConvertedSaleId, c.CreatedAt))
            .ToListAsync(ct);

        return new PagedResult<DeliveryChallanSummaryDto>(items, total, page, pageSize);
    }
}

public record GetDeliveryChallanByIdQuery(Guid Id) : IRequest<DeliveryChallanDetailDto>, IRepeatableReadRequest, IRequiresAnyPermission
{
    public IReadOnlyList<string> RequiredAnyPermissions => Muhaasib.Application.Sales.CreditNotes.GetCreditNotesQuery.SalesReadPermissions;
}

public sealed class GetDeliveryChallanByIdHandler : IRequestHandler<GetDeliveryChallanByIdQuery, DeliveryChallanDetailDto>
{
    private readonly IAppDbContext _db;

    public GetDeliveryChallanByIdHandler(IAppDbContext db) => _db = db;

    public async Task<DeliveryChallanDetailDto> Handle(GetDeliveryChallanByIdQuery request, CancellationToken ct)
    {
        var challan = await _db.Set<DeliveryChallan>()
            .AsNoTracking()
            .Include(c => c.Items)
            .FirstOrDefaultAsync(c => c.Id == request.Id, ct)
            ?? throw new DomainValidationException("delivery_challan_not_found", $"Delivery challan '{request.Id}' was not found.");

        return CreateDeliveryChallanHandler.MapToDetailDto(challan);
    }
}
